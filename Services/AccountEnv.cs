using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RewardsApp;

/// <summary>一个账号的表单输入（Password/TotpSecret 等敏感字段仅存于后端 .env，不落日志）。</summary>
public sealed class AccountInput
{
    /// <summary>0 表示新增；大于 0 表示编辑对应 ACCOUNT_&lt;index&gt; 槽位。</summary>
    public int Index { get; set; }
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string TotpSecret { get; set; } = "";
    public string RecoveryEmail { get; set; } = "";
    public string GeoLocale { get; set; } = "CN";
    public string LangCode { get; set; } = "zh-CN";
}

/// <summary>
/// 账号凭据直接维护在后端项目根的 <c>.env</c> 中（Control API 从进程环境读取 ACCOUNT_N_*）。
/// 这里只负责该文件里账号段的增删改查，其余行（注释 / 无关键）原样保留。
/// </summary>
public static class AccountEnv
{
    /// <summary>后端 .env 的完整路径；未找到后端目录时返回 null。</summary>
    public static string? EnvPath() => AppConfig.ResolveEnvFile();

    public static List<int> ListIndexes(string? path = null)
    {
        var set = new SortedSet<int>();
        path ??= EnvPath();
        if (path is null) return new List<int>();
        foreach (var line in ReadLines(path))
        {
            var (key, _) = Split(line);
            if (key is null) continue;
            int idx = IndexOfAccountKey(key, "EMAIL");
            if (idx > 0) set.Add(idx);
        }
        return new List<int>(set);
    }

    /// <summary>读取某账号的完整凭据（用于编辑预填）。文件不可读或账号不存在返回 false。</summary>
    public static bool TryLoad(int index, out AccountInput input, string? path = null)
    {
        input = new AccountInput { Index = index };
        path ??= EnvPath();
        if (path is null || !File.Exists(path)) return false;

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in ReadLines(path))
        {
            var (key, value) = Split(line);
            if (key is not null) map[key] = value;
        }

        string Get(string suffix) => map.TryGetValue($"ACCOUNT_{index}_{suffix}", out var v) ? v : "";
        input.Email = Get("EMAIL");
        input.Password = Get("PASSWORD");
        input.TotpSecret = Get("TOTP_SECRET");
        input.RecoveryEmail = Get("RECOVERY_EMAIL");
        input.GeoLocale = Get("GEO_LOCALE");
        if (input.GeoLocale.Length == 0) input.GeoLocale = "CN";
        input.LangCode = Get("LANG_CODE");
        if (input.LangCode.Length == 0) input.LangCode = "zh-CN";
        return input.Email.Length > 0;
    }

    /// <summary>新增或更新一个账号段。返回 (成功, 提示, 实际索引)。</summary>
    public static (bool ok, string message, int index) Save(AccountInput input, string? path = null)
    {
        path ??= EnvPath();
        if (path is null) return (false, "未找到后端目录，无法写入 .env", 0);
        if (string.IsNullOrWhiteSpace(input.Email)) return (false, "邮箱不能为空", 0);

        var lines = ReadLines(path);
        int index = input.Index;
        bool editing = index > 0;
        if (!editing)
        {
            int max = 0;
            foreach (var line in lines)
            {
                var (key, _) = Split(line);
                if (key is null) continue;
                int i = IndexOfAccountKey(key, "EMAIL");
                if (i > max) max = i;
            }
            index = max + 1;
        }
        else
        {
            lines = RemoveAccount(lines, index);
        }

        if (lines.Count > 0 && lines[^1].Trim().Length != 0) lines.Add("");
        lines.Add($"# ── 账户 {index} ──");
        lines.Add($"ACCOUNT_{index}_EMAIL={Escape(input.Email)}");
        lines.Add($"ACCOUNT_{index}_PASSWORD={Escape(input.Password)}");
        lines.Add($"ACCOUNT_{index}_TOTP_SECRET={Escape(input.TotpSecret)}");
        lines.Add($"ACCOUNT_{index}_RECOVERY_EMAIL={Escape(input.RecoveryEmail)}");
        lines.Add($"ACCOUNT_{index}_GEO_LOCALE={Escape(input.GeoLocale)}");
        lines.Add($"ACCOUNT_{index}_LANG_CODE={Escape(input.LangCode)}");

        if (!WriteAtomic(path, lines)) return (false, "写入 .env 失败", 0);
        return (true, editing ? "账号已更新" : "账号已添加", index);
    }

    /// <summary>删除一个账号段。返回 (成功, 提示)。</summary>
    public static (bool ok, string message) Delete(int index, string? path = null)
    {
        path ??= EnvPath();
        if (path is null || !File.Exists(path)) return (false, "未找到 .env，无法删除");
        var lines = ReadLines(path);
        var next = RemoveAccount(lines, index);
        if (next.Count == lines.Count) return (false, $"未找到账号 {index}");
        if (!WriteAtomic(path, next)) return (false, "写入 .env 失败");
        return (true, $"已删除账号 {index}");
    }

    // ---- .env 解析 / 改写 ----

    static List<string> ReadLines(string path) =>
        File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : new List<string>();

    /// <summary>把一行拆成 (键, 值)；空行与 # 注释返回 (null, "")。</summary>
    static (string? key, string value) Split(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0 || text[0] == '#') return (null, "");
        int eq = text.IndexOf('=');
        if (eq < 1) return (null, "");
        var key = text.Substring(0, eq).Trim();
        var value = text.Substring(eq + 1).Trim();
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            value = value.Substring(1, value.Length - 2);
        return (key, value);
    }

    /// <summary>若键形如 ACCOUNT_&lt;n&gt;_&lt;suffix&gt; 返回 n，否则返回 0。</summary>
    static int IndexOfAccountKey(string key, string suffix)
    {
        const string prefix = "ACCOUNT_";
        if (!key.StartsWith(prefix, StringComparison.Ordinal)) return 0;
        int underscore = key.IndexOf('_', prefix.Length);
        if (underscore < 0) return 0;
        var digits = key.Substring(prefix.Length, underscore - prefix.Length);
        if (!int.TryParse(digits, out int idx) || idx < 1) return 0;
        return string.Equals(key.Substring(underscore + 1), suffix, StringComparison.Ordinal) ? idx : 0;
    }

    static List<string> RemoveAccount(List<string> lines, int index)
    {
        var result = new List<string>(lines.Count);
        string prefix = $"ACCOUNT_{index}_";
        foreach (var line in lines)
        {
            var (key, _) = Split(line);
            if (key is not null && key.StartsWith(prefix, StringComparison.Ordinal))
            {
                if (result.Count > 0 && IsAccountHeader(result[^1], index)) result.RemoveAt(result.Count - 1);
                continue;
            }
            result.Add(line);
        }
        return result;
    }

    static bool IsAccountHeader(string line, int index)
    {
        var text = line.Trim();
        if (text.Length == 0 || text[0] != '#') return false;
        return text.Contains($"账户 {index}", StringComparison.Ordinal) ||
               text.Contains($"Account {index}", StringComparison.OrdinalIgnoreCase) ||
               text.Contains($"账户{index}", StringComparison.Ordinal);
    }

    static string Escape(string value) => (value ?? "").Replace("\r", "").Replace("\n", "").Trim();

    static bool WriteAtomic(string path, List<string> lines)
    {
        string? tmp = null;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(path))
            {
                try { File.Copy(path, path + ".bak", overwrite: true); } catch { /* 备份失败不阻断 */ }
            }
            tmp = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
            TrySetOwnerOnly(tmp);
            File.Move(tmp, path, overwrite: true);
            tmp = null;
            TrySetOwnerOnly(path);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tmp is not null)
            {
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    static void TrySetOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}
