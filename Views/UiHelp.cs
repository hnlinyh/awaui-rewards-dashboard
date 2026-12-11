using System;

namespace RewardsApp.Views;

/// <summary>视图层共用的纯函数格式化工具（NativeAOT 安全，无反射）。</summary>
public static class UiHelp
{
    static readonly string[] AvatarClasses = { "av-blue", "av-green", "av-orange", "av-purple" };

    public static string Initials(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "?";
        int at = email.IndexOf('@');
        string name = at > 0 ? email.Substring(0, at) : email;
        if (name.Length == 0) return "?";
        return name.Length == 1 ? name.ToUpperInvariant() : name.Substring(0, 2).ToUpperInvariant();
    }

    public static string AvatarClass(int index) => AvatarClasses[((index % AvatarClasses.Length) + AvatarClasses.Length) % AvatarClasses.Length];

    public static double PctNum(double? value, double? total)
    {
        if (value is not { } v || total is not { } t || t <= 0) return 0;
        double p = v / t * 100.0;
        if (p < 0) p = 0;
        if (p > 100) p = 100;
        return p;
    }

    public static int PctInt(double? value, double? total) => (int)Math.Round(PctNum(value, total));

    public static string Pct(double? value, double? total) => PctInt(value, total).ToString() + "%";

    public static string LevelLabel(int? level) => level switch
    {
        1 => "Lv1",
        2 => "Lv2",
        3 => "Lv3",
        null => "—",
        _ => "Lv" + level,
    };

    public static string YesNo(bool value, string yes = "是", string no = "否") => value ? yes : no;

    public static string ShortEmail(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "—";
        int at = email.IndexOf('@');
        return at > 0 ? email.Substring(0, at) : email;
    }

    public static string Or(string? value, string fallback = "—") => string.IsNullOrEmpty(value) ? fallback : value!;
}
