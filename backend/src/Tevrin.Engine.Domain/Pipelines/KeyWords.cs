namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>Turns keys into words for default texts.</summary>
public static class KeyWords
{
    /// <summary><c>release_completed</c> → "Release completed": underscores and hyphens become spaces, the first letter
    /// upper-case.</summary>
    public static string Humanise(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var words = key.Replace('_', ' ').Replace('-', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>"Review cycle" → "review cycle": the first letter lower-cased (for use mid-sentence).</summary>
    public static string LowerFirst(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length > 0 && char.IsUpper(text[0]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;
    }
}
