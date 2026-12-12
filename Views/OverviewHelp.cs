using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AwAUI.Svg;
using AwAUI.UI;
using RewardsApp;

namespace RewardsApp.Views;

/// <summary>总览视图的一行账号行进（Store.Accounts 按邮箱合并 Points / Run 的实时结果）。</summary>
public sealed class OverviewAccountRow
{
    public string Email = "—";
    /// <summary>头像循环样式：av1…av4。</summary>
    public string Avatar = "av1";
    /// <summary>头像字母：邮箱首字母大写。</summary>
    public string Letter = "?";
    /// <summary>小字副标题：`{地区} · {状态}`。</summary>
    public string Subtitle = "—";
    /// <summary>搜索进度：`已得 / 目标`，未知为「未确认 / ?」。</summary>
    public string SearchText = "未确认 / ?";
    /// <summary>搜索进度行内颜色（进行中蓝 / 已完成绿 / 空=未知）。</summary>
    public string SearchStyle = "";
    /// <summary>搜索进度未知时的 muted 附加 class。</summary>
    public string SearchCls = "muted";
    /// <summary>今日积分：`+N` 或「未确认 / ?」。</summary>
    public string PointsText = "未确认 / ?";
    public string PointsCls = "muted";
    /// <summary>右侧收益位：执行中… / +N / 待执行 / 异常。</summary>
    public string GainText = "待执行";
    public string GainStyle = "color:var(--ink-3)";
}

/// <summary>总览视图专用纯函数与投影工具（NativeAOT 安全，无反射）。</summary>
public static class OverviewHelp
{
    // ---- 区域 ----

    /// <summary>两字母区域代码 → 中文（US→美区 CN→国区 HK→港区 TW→台区，其他原样）。</summary>
    public static string RegionLabel(string? geo)
    {
        if (string.IsNullOrEmpty(geo) || geo == "auto") return "自动";
        return geo.ToUpperInvariant() switch
        {
            "US" => "美区",
            "CN" => "国区",
            "HK" => "港区",
            "TW" => "台区",
            var c => c,
        };
    }

    /// <summary>区域短名（美 / 国 / 港 / 台，其他原样），用于「来源」列。</summary>
    public static string RegionShort(string? geo)
    {
        if (string.IsNullOrEmpty(geo) || geo == "auto") return "自";
        return geo.ToUpperInvariant() switch
        {
            "US" => "美",
            "CN" => "国",
            "HK" => "港",
            "TW" => "台",
            var c => c,
        };
    }

    /// <summary>该区域是否正是 cap-row 的四地区之一。</summary>
    static bool RegionCode(string? geo, string code) =>
        !string.IsNullOrEmpty(geo) && string.Equals(geo, code, StringComparison.OrdinalIgnoreCase);

    /// <summary>某地区的账号余额之和；无账号「—」，有账号但余额全未知「未确认」。</summary>
    public static string RegionBalanceText(List<AccountSlotDto> slots, List<PointsAccountDto> points, string code)
    {
        var regionSlots = slots.Where(s => RegionCode(s.GeoLocale, code)).ToList();
        if (regionSlots.Count == 0) return "—";
        double sum = 0;
        bool any = false;
        foreach (var s in regionSlots)
        {
            var p = MatchEmail(points, s.Email);
            if (p is { PointsKnown: true, Balance: { } b }) { sum += b; any = true; }
        }
        return any ? Fmt.Num(sum) : "未确认";
    }

    // ---- 头像 ----

    /// <summary>邮箱首字母（大写）；空邮箱「?」。</summary>
    public static string Letter(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "?";
        char c = email[0];
        return char.ToUpperInvariant(c).ToString();
    }

    /// <summary>按序号循环 av1…av4。</summary>
    public static string AvatarClass(int orderIndex)
    {
        int n = ((orderIndex % 4) + 4) % 4 + 1;
        return "av" + n.ToString(CultureInfo.InvariantCulture);
    }

    // ---- 状态 ----

    /// <summary>运行状态 → 中文（与 Fmt.StatusLabel 一致，未开始显示「等待执行」）。</summary>
    public static string StatusText(string? status) => status switch
    {
        "running" => "运行中",
        "starting" => "启动中",
        "stopping" => "停止中",
        "completed" => "已完成",
        "partial" => "部分失败",
        "failed" => "失败",
        "interrupted" => "中断",
        "cancelled" => "已取消",
        "skipped" => "已跳过",
        null or "" => "等待执行",
        var s => s,
    };

    /// <summary>连签伙伴标识 → 中文名（bing→必应搜索连签 / dailyset→每日任务连签 / bingapp→必应 App 连签）。</summary>
    public static string StreakName(StreakDto st) => st.Partner switch
    {
        "bing" => "必应搜索连签",
        "dailyset" => "每日任务连签",
        "bingapp" => "必应 App 连签",
        _ => string.IsNullOrEmpty(st.Label) ? st.Partner : st.Label!,
    };

    // ---- 任务类别 ----

    /// <summary>把后端活动标识归到 搜索 / 任务 / 打卡 三类。</summary>
    public static string CategoryOf(string? activity)
    {
        var s = (activity ?? "").ToLowerInvariant();
        if (s.Contains("search") || s.Contains("visual")) return "search";
        if (s.Contains("checkin") || s.Contains("check-in") || s.Contains("streak") || s.Contains("claimreward"))
            return "checkin";
        return "task";
    }

    // ---- 搜索进度 ----

    /// <summary>从 SearchSummary + Earnable 推出（本次已得, 已得+待赚）；任一缺失返回 null。</summary>
    public static (double? earned, double? target) SearchProgress(SearchSummaryDto? ss, EarnableDto? earnable)
    {
        if (ss is null) return (null, null);
        bool anyEarned = ss.Total.HasValue || ss.Desktop.HasValue || ss.Mobile.HasValue || ss.Bonus.HasValue;
        if (!anyEarned) return (null, null);
        double earned = ss.Total ?? ((ss.Desktop ?? 0) + (ss.Mobile ?? 0) + (ss.Bonus ?? 0));
        if (earnable is null || (!earnable.Browser.HasValue && !earnable.Mobile.HasValue)) return (earned, null);
        double remaining = (earnable.Browser ?? 0) + (earnable.Mobile ?? 0);
        return (earned, earned + remaining);
    }

    // ---- 行投影 ----

    static T? MatchEmail<T>(List<T> list, string email) where T : class
    {
        foreach (var item in list)
        {
            string? e = item switch
            {
                PointsAccountDto p => p.Email,
                RunAccountDto r => r.Email,
                AccountSlotDto s => s.Email,
                _ => null,
            };
            if (string.Equals(e, email, StringComparison.OrdinalIgnoreCase)) return item;
        }
        return null;
    }

    /// <summary>按 Store.Accounts 顺序构建账号行进行；无槽位时退回 Points 账号列表。</summary>
    public static List<OverviewAccountRow> BuildRows(
        List<AccountSlotDto> slots, List<PointsAccountDto> points, RunSummaryDto? run)
    {
        var rows = new List<OverviewAccountRow>();
        var runAccs = run?.Accounts ?? new List<RunAccountDto>();

        // 账号清单：优先 Store.Accounts；为空则用 Points 账号。
        var ordered = new List<(string email, string? geo, int level)>();
        if (slots.Count > 0)
        {
            foreach (var s in slots.OrderBy(s => s.Index))
                ordered.Add((s.Email, s.GeoLocale, s.Level ?? 0));
        }
        else
        {
            foreach (var p in points)
                ordered.Add((p.Email, null, p.Level ?? 0));
        }

        int order = 0;
        foreach (var (email, geo, _) in ordered)
        {
            var p = MatchEmail(points, email);
            var r = MatchEmail(runAccs, email);

            var row = new OverviewAccountRow
            {
                Email = email,
                Avatar = AvatarClass(order),
                Letter = Letter(email),
                Subtitle = RegionLabel(geo) + " · " + StatusText(r?.Status),
            };

            // 搜索进度
            var (earned, target) = SearchProgress(r?.SearchSummary ?? p?.SearchSummary, r?.Earnable);
            if (earned is { } e && target is { } t && t > 0)
            {
                row.SearchText = Fmt.Num(e) + " / " + Fmt.Num(t);
                row.SearchCls = "";
                row.SearchStyle = e >= t - 0.01 ? "color:var(--green-ink)" : "color:var(--blue-ink)";
            }

            // 今日积分
            double? collected = p?.Collected ?? r?.CollectedPoints ?? r?.Live?.Gained;
            if (collected is { } c)
            {
                row.PointsText = Fmt.Signed(c);
                row.PointsCls = "";
            }

            // 右侧收益位
            switch (r?.Status)
            {
                case "running":
                case "starting":
                    row.GainText = "执行中…";
                    row.GainStyle = "";
                    break;
                case "completed":
                    row.GainText = collected is { } c2 ? Fmt.Signed(c2) : "已完成";
                    row.GainStyle = "";
                    break;
                case "failed":
                case "interrupted":
                    row.GainText = "异常";
                    row.GainStyle = "";
                    break;
                default:
                    row.GainText = "待执行";
                    row.GainStyle = "color:var(--ink-3)";
                    break;
            }

            rows.Add(row);
            order++;
        }

        return rows;
    }

    // ---- 格式化 ----

    /// <summary>今天的中文日期，如「2026年12月12日 星期六」。</summary>
    public static string TodayLabel()
    {
        var now = DateTime.Now;
        string week = now.DayOfWeek switch
        {
            DayOfWeek.Monday => "星期一",
            DayOfWeek.Tuesday => "星期二",
            DayOfWeek.Wednesday => "星期三",
            DayOfWeek.Thursday => "星期四",
            DayOfWeek.Friday => "星期五",
            DayOfWeek.Saturday => "星期六",
            _ => "星期日",
        };
        return $"{now.Year}年{now.Month}月{now.Day}日 {week}";
    }

    /// <summary>ISO 时间 → 本地 HH:mm；不可解析「—」。</summary>
    public static string TimeHm(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        return d.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>比例 → 百分比文字；null「未确认 / ?」。</summary>
    public static string PctText(double? ratio)
    {
        if (ratio is not { } r) return "未确认 / ?";
        return ((int)Math.Round(r * 100)).ToString(CultureInfo.InvariantCulture) + "%";
    }

    // ---- 动态圆环 SVG ----

    const double C86 = 540.4;   // 2π·86
    const double C64 = 402.1;   // 2π·64
    const double C42 = 263.9;   // 2π·42

    /// <summary>一段弧：dasharray 写成「弧长 周长」而不是用 dashoffset——AwAUI.Svg 对 dashoffset 的方向与浏览器相反，
    /// 浏览器写法在这里会让弧从别处起画。比例不足 0.5% 时不画（round 线帽会把零长度的弧画成一个点）。</summary>
    static void AppendArc(StringBuilder sb, string stroke, double circumference, double? ratio)
    {
        double r = ratio ?? 0;
        if (r <= 0.005) return;
        if (r > 1) r = 1;
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"").Append((circumference / (2 * Math.PI)).ToString("0", CultureInfo.InvariantCulture))
          .Append("\" stroke=\"").Append(stroke)
          .Append("\" stroke-dasharray=\"").Append((circumference * r).ToString("0.0", CultureInfo.InvariantCulture))
          .Append(' ').Append(circumference.ToString("0.0", CultureInfo.InvariantCulture)).Append("\"/>");
    }

    /// <summary>
    /// 三环进度图：viewBox 0 0 200 200，rotate(-90) 让弧从 12 点起顺时针画。
    /// 颜色直接写 stroke 属性（SvgDocument 内部节点选不到全局 CSS），夜间用夜间 token 值。
    /// 比例 null 或 0 时只有轨道。
    /// </summary>
    public static SvgDocument BuildRingsDoc(bool dark, double? blue, double? green, double? purple)
    {
        string track = dark ? "#3A3A3C" : "#EDEEF1";
        string cBlue = dark ? "#0A84FF" : "#007AFF";
        string cGreen = dark ? "#30D158" : "#34C759";
        string cPurple = dark ? "#BF5AF2" : "#AF52DE";

        var sb = new StringBuilder(640);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 200\">");
        sb.Append("<g transform=\"rotate(-90 100 100)\" fill=\"none\" stroke-linecap=\"round\" stroke-width=\"14\">");
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"86\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cBlue, C86, blue);
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"64\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cGreen, C64, green);
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"42\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cPurple, C42, purple);
        sb.Append("</g></svg>");

        try
        {
            return SvgDocument.Parse(sb.ToString(), ImagingSvgImageResolver.DefaultOptions);
        }
        catch
        {
            // 兜底：一张只有空轨道的文档，绝不返回 null。
            const string empty = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 200\"><g fill=\"none\"></g></svg>";
            return SvgDocument.Parse(empty, ImagingSvgImageResolver.DefaultOptions);
        }
    }
}
