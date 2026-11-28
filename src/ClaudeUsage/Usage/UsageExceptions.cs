namespace ClaudeUsage.Usage;

/// <summary>The usage text could not be obtained (exe missing, timeout, error envelope, ...).</summary>
public sealed class UsageSourceException : Exception
{
    public UsageSourceException()
    {
    }

    public UsageSourceException(string message)
        : base(message)
    {
    }

    public UsageSourceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The (truncated) process output, when there was any.</summary>
    public string? RawOutput { get; init; }
}

/// <summary>The usage text was obtained but none of the expected lines could be parsed.</summary>
public sealed class UsageParseException : Exception
{
    public UsageParseException()
    {
    }

    public UsageParseException(string message)
        : base(message)
    {
    }

    public UsageParseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public string RawText { get; init; } = "";

    /// <summary>
    /// The text is Claude Code's session cost summary rather than plan usage: claude is not using a claude.ai login
    /// (an API key or setup-token takes precedence, or it is not logged in). <see cref="Exception.Message"/> says so.
    /// </summary>
    public bool IsCostSummary { get; init; }
}
