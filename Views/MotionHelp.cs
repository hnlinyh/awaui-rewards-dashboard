using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.UI;

namespace RewardsApp.Views;

/// <summary>
/// 纯前端动效与交互辅助（NativeAOT 安全，零反射）：
/// 1) <see cref="SlidingIndicator"/>：按下即走、离行折返、跨布局同步的滑动指示器（用于顶栏导航与分段选择器）；
/// 2) <see cref="ExitGate"/>：可打断的 CSS 离场守门器（用于菜单、弹窗、灯箱、浮动条）；
/// 3) <see cref="SpinTracker"/>：图标转满整圈再停正守门器（用于刷新按钮）。
/// </summary>
public sealed class SlidingIndicator : IDisposable
{
    public Ref<Element> Box { get; } = new();
    public Ref<Element> Thumb { get; } = new();

    UIRoot? _root;
    Action<UIRoot>? _layoutHandler;
    IDisposable? _enableTimer;
    Action? _onPlacedChanged;
    Element? _preview;

    bool _placed;
    float _lastX = float.NaN;
    float _lastY = float.NaN;
    float _lastW = float.NaN;
    float _lastH = float.NaN;

    public bool IsPlaced => _placed;

    public void Attach(UIRoot? root, Action? onPlacedChanged = null)
    {
        if (onPlacedChanged is not null) _onPlacedChanged = onPlacedChanged;
        if (ReferenceEquals(_root, root))
        {
            SyncToActive(animate: _placed);
            return;
        }
        Detach(resetPlaced: false);
        _root = root;
        if (root is not null)
        {
            _layoutHandler = _ => OnLayoutCompleted();
            root.LayoutCompleted += _layoutHandler;
        }
        SyncToActive(animate: false);
    }

    public void Detach(bool resetPlaced = true)
    {
        if (_root is not null && _layoutHandler is not null)
            _root.LayoutCompleted -= _layoutHandler;
        _root = null;
        _layoutHandler = null;
        _enableTimer?.Dispose();
        _enableTimer = null;
        _preview = null;
        if (resetPlaced)
        {
            _placed = false;
            _lastX = _lastY = _lastW = _lastH = float.NaN;
        }
    }

    public void Dispose() => Detach();

    void OnLayoutCompleted()
    {
        var target = _preview is { IsAttached: true } ? _preview : FindActiveItem();
        if (target is not null) MoveTo(target, animate: _placed);
        else if (_placed) HideThumb();
    }

    public void NotifyActiveChanged(UIRoot? root)
    {
        _preview = null;
        if (_root is null && root is not null) Attach(root);
        if (root is not null)
            root.RequestAfterLayout(() => SyncToActive(animate: _placed));
        else
            SyncToActive(animate: _placed);
    }

    public Element? OnItemPointerDown(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || e.IsSynthetic) return null;
        var target = e.CurrentTarget;
        if (target is null) return null;
        _preview = target;
        MoveTo(target, animate: true);
        return target;
    }

    public void OnItemPointerLeave(PointerEvent e)
    {
        if ((e.Buttons & PointerButtons.Left) == 0) return;
        _preview = null;
        SyncToActive(animate: true);
    }

    public void OnItemPointerCancel()
    {
        _preview = null;
        SyncToActive(animate: true);
    }

    public void OnItemPointerUp()
    {
        if (_preview is null) return;
        _preview = null;
        _root?.RequestAfterLayout(() =>
        {
            if (_preview is null) SyncToActive(animate: true);
        });
    }

    public void SyncToActive(bool animate = true)
    {
        var active = FindActiveItem();
        if (active is null)
        {
            if (_placed) HideThumb();
            return;
        }
        MoveTo(active, animate);
    }

    Element? FindActiveItem()
    {
        var box = Box.Current;
        if (box is null) return null;
        foreach (var child in box.ElementChildren)
        {
            if (child.HasClass("active")) return child;
        }
        return null;
    }

    void HideThumb()
    {
        var thumb = Thumb.Current;
        if (thumb is null) return;
        thumb.SetStyleOverride("opacity", "0");
    }

    void MoveTo(Element item, bool animate)
    {
        var box = Box.Current;
        var thumb = Thumb.Current;
        if (box is null || thumb is null || !box.IsAttached || !item.IsAttached) return;

        var br = box.BoundingRect;
        var ir = item.BoundingRect;
        if (br.Width <= 0 || ir.Width <= 0 || ir.Height <= 0) return;

        float x = ir.Left - br.Left + (float)box.ScrollController.OffsetX;
        float y = ir.Top - br.Top + (float)box.ScrollController.OffsetY;
        float w = ir.Width;
        float h = ir.Height;

        bool firstPlace = !_placed;
        if (!firstPlace &&
            MathF.Abs(x - _lastX) < 0.25f &&
            MathF.Abs(y - _lastY) < 0.25f &&
            MathF.Abs(w - _lastW) < 0.25f &&
            MathF.Abs(h - _lastH) < 0.25f)
        {
            return;
        }

        _lastX = x;
        _lastY = y;
        _lastW = w;
        _lastH = h;

        var inv = CultureInfo.InvariantCulture;
        string tf = string.Create(inv, $"translate({x:0.##}px, {y:0.##}px)");
        string ws = string.Create(inv, $"{w:0.##}px");
        string hs = string.Create(inv, $"{h:0.##}px");

        if (firstPlace || !animate)
        {
            _enableTimer?.Dispose();
            _enableTimer = null;
            thumb.SetStyleOverrides([
                new("transition", "none"),
                new("transform", tf),
                new("width", ws),
                new("height", hs),
                new("opacity", "1"),
            ]);
            if (firstPlace)
            {
                _placed = true;
                _onPlacedChanged?.Invoke();
            }
            ScheduleEnableTransition(thumb);
            return;
        }

        thumb.SetStyleOverrides([
            new("transform", tf),
            new("width", ws),
            new("height", hs),
            new("opacity", "1"),
        ]);
    }

    void ScheduleEnableTransition(Element thumb)
    {
        var root = _root;
        if (root?.Clock is { } clock)
        {
            _enableTimer = clock.Schedule(TimeSpan.FromMilliseconds(24), () =>
            {
                _enableTimer = null;
                if (thumb.IsAttached) thumb.SetStyleOverride("transition", null);
            });
        }
        else if (root is not null)
        {
            root.RequestAfterLayout(() =>
            {
                if (thumb.IsAttached) thumb.SetStyleOverride("transition", null);
            });
        }
        else
        {
            thumb.SetStyleOverride("transition", null);
        }
    }
}

/// <summary>可打断的 CSS 离场守门器：关闭时先保留 DOM 并附加 .leaving 类播放非对称退场，结束后再卸载；中途重开立即打断复位。</summary>
public sealed class ExitGate : IDisposable
{
    IDisposable? _timer;

    public bool Mounted { get; private set; }
    public bool Leaving { get; private set; }

    public bool Sync(bool wantOpen, UIRoot? root, int exitMs, Action notify)
    {
        if (wantOpen) return Open(notify);
        return Close(root, exitMs, notify);
    }

    public bool Open(Action notify)
    {
        _timer?.Dispose();
        _timer = null;
        if (Mounted && !Leaving) return false;
        Mounted = true;
        Leaving = false;
        notify();
        return true;
    }

    public bool Close(UIRoot? root, int exitMs, Action notify)
    {
        if (!Mounted) return false;
        if (Leaving) return false;
        _timer?.Dispose();
        _timer = null;

        if (root?.Clock is { } clock && exitMs > 0)
        {
            Leaving = true;
            notify();
            _timer = clock.Schedule(TimeSpan.FromMilliseconds(exitMs), () =>
            {
                _timer = null;
                Mounted = false;
                Leaving = false;
                notify();
            });
            return true;
        }

        Mounted = false;
        Leaving = false;
        notify();
        return true;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}

/// <summary>刷新图标旋转守门器：结束时按当前相位补足剩余时间转满当前 360° 整圈后再停下，避免生硬回弹归零。</summary>
public sealed class SpinTracker : IDisposable
{
    long _startTicks;
    IDisposable? _stopTimer;

    public bool Spinning { get; private set; }

    public void Start(Action notify)
    {
        _stopTimer?.Dispose();
        _stopTimer = null;
        _startTicks = Stopwatch.GetTimestamp();
        if (!Spinning)
        {
            Spinning = true;
            notify();
        }
    }

    public void Stop(UIRoot? root, Action notify, int periodMs = 700)
    {
        if (!Spinning) return;
        _stopTimer?.Dispose();
        _stopTimer = null;

        double elapsedMs = (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency;
        double rem = elapsedMs < periodMs
            ? periodMs - elapsedMs
            : periodMs - (elapsedMs % periodMs);

        if (rem < 24 || root?.Clock is not { } clock)
        {
            Spinning = false;
            notify();
            return;
        }

        _stopTimer = clock.Schedule(TimeSpan.FromMilliseconds(rem), () =>
        {
            _stopTimer = null;
            Spinning = false;
            notify();
        });
    }

    public void Dispose()
    {
        _stopTimer?.Dispose();
        _stopTimer = null;
    }
}

/// <summary>弹层锚点计算辅助。</summary>
public static class PopAnchor
{
    /// <summary>根据触发元素宽度计算相对弹窗左缘的水平中心锚点 --ox 数值字符串（用于挂载帧即定位）。</summary>
    public static string FormatTopOrigin(Element? trigger, float minOx = 18f, float maxOx = 200f, float fallbackOx = 56f)
    {
        float ox = fallbackOx;
        if (trigger is not null)
        {
            float w = trigger.BoundingRect.Width;
            if (w > 0) ox = Math.Clamp(w * 0.5f, minOx, maxOx);
        }
        return string.Create(CultureInfo.InvariantCulture, $"{ox:0.##}px");
    }

    /// <summary>根据触发元素宽度计算相对弹窗左缘的水平中心锚点 --ox。</summary>
    public static void ApplyTopOrigin(Element? trigger, Element? menu, float minOx = 18f, float maxOx = 200f)
    {
        if (trigger is null || menu is null) return;
        float w = trigger.BoundingRect.Width;
        if (w <= 0) return;
        menu.SetStyleOverride("--ox", FormatTopOrigin(trigger, minOx, maxOx));
    }
}
