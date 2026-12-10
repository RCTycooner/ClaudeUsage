using System.IO;
using ClaudeUsage.Profiles;

namespace ClaudeUsage.Storage;

/// <summary>
/// One history file per account: named after the account a profile is logged in to, so the history follows the
/// subscription (and the single-account history.jsonl of older versions can be handed to the right one).
/// </summary>
public static class HistoryFiles
{
    public const string LegacyFileName = "history.jsonl";

    /// <summary>"history-&lt;account id&gt;.jsonl", or "history-&lt;folder name&gt;.jsonl" when the account is unknown.</summary>
    public static string FileName(ClaudeProfile profile, string? accountId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string key = accountId ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(profile.ConfigDir)).TrimStart('.');
        return $"history-{Sanitize(key)}.jsonl";
    }

    /// <summary>Moves an older version's history.jsonl to <paramref name="fileName"/>, unless that already exists.</summary>
    public static void MigrateLegacy(string folder, string fileName)
    {
        string legacy = Path.Combine(folder, LegacyFileName);
        string target = Path.Combine(folder, fileName);
        try
        {
            if (File.Exists(legacy) && !File.Exists(target))
            {
                File.Move(legacy, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left where it is; tried again at the next start.
        }
    }

    private static string Sanitize(string key)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = key.Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray();
        return chars.Length > 0 ? new string(chars) : "default";
    }
}
