using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI.Svg;
using AwAUI.Text;
using AwAUI.UI;
using RewardsApp;

namespace RewardsApp.Views;

/// <summary>历史页图表图例项：某账号前缀与它的系列颜色。</summary>
public sealed class HistoryLegendItem
{
    public string Email { get; init; } = "";
    public string Label { get; init; } = "";
    public string Color { get; init; } = "";
}

/// <summary>历史页图表模型：解析好的 SVG 文档 + 图例账号 + 未确认运行数。</summary>
public sealed class HistoryChartModel
{
    public SvgDocument Doc { get; init; } = null!;
    public List<HistoryLegendItem> Accounts { get; init; } = new();
    public int Unconfirmed { get; init; }
}

/// <summary>把真实运行历史聚合成按天堆叠柱状图（原稿 viewBox 0 0 760 260 的几何）。</summary>
public static class HistoryChart
{
    // 原稿配色：昼间用设计 token 实色，夜间用对应夜间色。
    static readonly string[] DayColors = { "#007AFF", "#34C759", "#FF9500", "#AF52DE" };
    static readonly string[] NightColors = { "#0A84FF", "#30D158", "#FF9F0A", "#BF5AF2" };
    const string OtherKey = "（未分账号）";

    const double PlotLeft = 40;
    const double PlotRight = 748;
    const double TopY = 40;
    const double BaseY = 222;

    /// <summary>带文字渲染器的解析选项。AwAUI.Svg 只有在选项带 TextRenderer 时才保留 &lt;text&gt;，坐标轴文字全靠它；
    /// 文字引擎挂在已挂载组件的 Root 上，由 HistoryView 在取模型时调用 <see cref="AttachTextEngine"/> 补上。</summary>
    public static SvgParseOptions? TextOptions { get; private set; }

    public static void AttachTextEngine(TextEngine? engine)
    {
        if (engine is null || TextOptions is not null) return;
        TextOptions = new SvgParseOptions
        {
            ImageResolver = ImagingSvgImageResolver.Instance,
            TextRenderer = new TextEngineSvgTextRenderer(engine),
        };
    }

    public static HistoryChartModel Build(List<RunHistoryDto> history, int rangeDays, bool dark)
    {
        if (rangeDays <= 0) rangeDays = 14;
        var today = DateTimeOffset.Now.Date;
        var start = today.AddDays(-(rangeDays - 1));

        // 1) 取范围内心跳：解析开始时间，按本地日期归桶。
        var inRange = new List<(RunHistoryDto Run, DateTime Day)>();
        foreach (var r in history)
        {
            if (string.IsNullOrEmpty(r.StartedAt) || !DateTimeOffset.TryParse(r.StartedAt, out var d)) continue;
            var day = d.ToLocalTime().Date;
            if (day >= start && day <= today) inRange.Add((r, day));
        }
        inRange.Sort((a, b) => string.CompareOrdinal(a.Run.StartedAt ?? "", b.Run.StartedAt ?? ""));

        // 2) 账号顺序（首个出现顺序决定颜色）+ 未确认运行数。
        var accOrder = new List<string>();
        int unconfirmed = 0;
        foreach (var (run, _) in inRange)
        {
            bool known = run.PointsKnown && run.Collected.HasValue;
            if (!known) { unconfirmed++; continue; }
            bool any = false;
            if (run.Accounts != null)
                foreach (var a in run.Accounts)
                {
                    if (a.PointsKnown && a.Collected.HasValue)
                    {
                        any = true;
                        if (!accOrder.Contains(a.Email)) accOrder.Add(a.Email);
                    }
                }
            if (!any && !accOrder.Contains(OtherKey)) accOrder.Add(OtherKey);
        }

        var palette = dark ? NightColors : DayColors;
        string ColorFor(string key)
        {
            int idx = accOrder.IndexOf(key);
            if (idx < 0) idx = 0;
            return palette[idx % palette.Length];
        }

        // 3) 按天累积每账号堆叠值。
        var buckets = new Dictionary<DateTime, Dictionary<string, double>>();
        foreach (var (run, day) in inRange)
        {
            bool known = run.PointsKnown && run.Collected.HasValue;
            if (!known) continue;
            if (!buckets.TryGetValue(day, out var seg)) { seg = new Dictionary<string, double>(); buckets[day] = seg; }
            bool any = false;
            if (run.Accounts != null)
                foreach (var a in run.Accounts)
                {
                    if (a.PointsKnown && a.Collected.HasValue && a.Collected.Value > 0)
                    {
                        any = true;
                        seg[a.Email] = seg.TryGetValue(a.Email, out var cur) ? cur + a.Collected.Value : a.Collected.Value;
                        if (!accOrder.Contains(a.Email)) accOrder.Add(a.Email);
                    }
                }
            if (!any)
            {
                double v = run.Collected ?? 0;
                seg[OtherKey] = seg.TryGetValue(OtherKey, out var cur) ? cur + v : v;
                if (!accOrder.Contains(OtherKey)) accOrder.Add(OtherKey);
            }
        }

        // 4) 轴上限。
        double maxTotal = 0;
        for (int i = 0; i < rangeDays; i++)
        {
            var day = start.AddDays(i);
            if (buckets.TryGetValue(day, out var seg))
            {
                double sum = 0;
                foreach (var v in seg.Values) sum += v;
                if (sum > maxTotal) maxTotal = sum;
            }
        }
        double axisMax = NiceMax(maxTotal);

        // 5) 生成 SVG。
        string grid = dark ? "#2C2C2E" : "#ECECEF";
        string axis = dark ? "#8E8E93" : "#9A9AA0";
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 760 260\">");

        // 网格线 + Y 轴刻度（0..上限，均分四段）
        sb.Append("<g stroke=\"").Append(grid).Append("\" stroke-width=\"1\" fill=\"none\">");
        for (int k = 0; k < 5; k++)
        {
            double gy = TopY + (BaseY - TopY) * k / 4.0;
            sb.Append("<line x1=\"").Append(PlotLeft.ToString("0.#", inv)).Append("\" y1=\"").Append(gy.ToString("0.#", inv))
              .Append("\" x2=\"").Append(PlotRight.ToString("0.#", inv)).Append("\" y2=\"").Append(gy.ToString("0.#", inv)).Append("\" />");
        }
        sb.Append("</g>");
        sb.Append("<g fill=\"").Append(axis).Append("\" font-family=\"sans-serif\" font-size=\"10\">");
        for (int k = 0; k < 5; k++)
        {
            double gy = TopY + (BaseY - TopY) * k / 4.0;
            double val = axisMax * (4 - k) / 4.0;
            sb.Append("<text x=\"34\" y=\"").Append((gy + 4).ToString("0.#", inv)).Append("\" text-anchor=\"end\">")
              .Append(((long)Math.Round(val)).ToString(inv)).Append("</text>");
        }
        sb.Append("</g>");

        // 堆叠柱
        double plotW = PlotRight - PlotLeft;
        double slot = plotW / rangeDays;
        double barW = Math.Min(26.0, slot - 3.0);
        if (barW < 4) barW = 4;
        double scale = (BaseY - TopY) / axisMax;
        sb.Append("<g>");
        for (int i = 0; i < rangeDays; i++)
        {
            var day = start.AddDays(i);
            if (!buckets.TryGetValue(day, out var seg)) continue;
            double cx = PlotLeft + slot * (i + 0.5);
            double x = cx - barW / 2.0;
            double curY = BaseY;
            foreach (var key in accOrder)
            {
                if (!seg.TryGetValue(key, out var val) || val <= 0) continue;
                double h = val * scale;
                if (h <= 0.3) { curY -= h; continue; }
                double y = curY - h;
                sb.Append("<rect x=\"").Append(x.ToString("0.##", inv)).Append("\" y=\"").Append(y.ToString("0.##", inv))
                  .Append("\" width=\"").Append(barW.ToString("0.##", inv)).Append("\" height=\"").Append(h.ToString("0.##", inv))
                  .Append("\" rx=\"3\" fill=\"").Append(ColorFor(key)).Append("\" />");
                curY -= h;
            }
        }
        sb.Append("</g>");

        // X 轴日期标签（最后一天写「今天」）
        sb.Append("<g fill=\"").Append(axis).Append("\" font-family=\"sans-serif\" font-size=\"9.5\">");
        for (int i = 0; i < rangeDays; i++)
        {
            bool isLast = i == rangeDays - 1;
            if (rangeDays > 16 && !isLast && (i % 2) == 1) continue;
            var day = start.AddDays(i);
            double cx = PlotLeft + slot * (i + 0.5);
            string label = isLast ? "今天" : day.ToString("MM-dd", inv);
            sb.Append("<text x=\"").Append(cx.ToString("0.#", inv)).Append("\" y=\"242\" text-anchor=\"middle\">")
              .Append(label).Append("</text>");
        }
        sb.Append("</g>");

        sb.Append("</svg>");

        var doc = SvgDocument.Parse(sb.ToString(), TextOptions ?? ImagingSvgImageResolver.DefaultOptions);

        var legend = new List<HistoryLegendItem>();
        foreach (var key in accOrder)
        {
            legend.Add(new HistoryLegendItem
            {
                Email = key,
                Label = key == OtherKey ? "未分账号" : Prefix(key),
                Color = ColorFor(key),
            });
        }

        return new HistoryChartModel { Doc = doc, Accounts = legend, Unconfirmed = unconfirmed };
    }

    static string Prefix(string email)
    {
        int at = email.IndexOf('@');
        return at > 0 ? email.Substring(0, at) : email;
    }

    static double NiceMax(double max)
    {
        if (max <= 0) return 150;
        double step = 150;
        return Math.Ceiling(max / step) * step;
    }
}
