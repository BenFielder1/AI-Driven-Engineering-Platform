using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tevrin.Packs.Careers;

/// <summary>What <see cref="ApplicationRenderer"/> renders: the run's artifacts, the posting URL and the fact-checker's
/// warnings.</summary>
public sealed record ApplicationInputs(
    TailoredCv Cv,
    CoverLetter Letter,
    CandidateContact Contact,
    Job Job,
    FitResult Fit,
    string? PostingUrl,
    IReadOnlyList<FactCheckWarning> Warnings);

/// <summary>
/// FR-387, §4.82: the application pack (Markdown), pure and deterministic: the same inputs give the same bytes. The
/// layout, blocks separated by one blank line:
/// <code>
/// # Application: &lt;title&gt;, &lt;company&gt;
/// &gt; Fit &lt;score&gt; (&lt;band&gt;) · &lt;posting url or "no URL"&gt; · Review before sending: Tevrin sends nothing.
/// &gt; Fact-checker warnings: &lt;n, or "none"&gt;
/// &gt; - &lt;stage&gt; &lt;path&gt;: &lt;reason&gt; ("&lt;claim&gt;")     (one line per warning)
/// ---
/// # &lt;name&gt;
/// &lt;headline&gt;
/// &lt;email&gt; · &lt;phone&gt; · &lt;location&gt; · &lt;links joined by " · "&gt;
/// ## Summary / ## Experience (### &lt;title&gt;, &lt;employer&gt;, its dates, its bullets) / ## Education / ## Certifications / ## Skills
/// ---
/// # Cover letter
/// &lt;greeting&gt;, the paragraphs, then &lt;signOff&gt; and &lt;name&gt; on the next line
/// </code>
/// Empty sections, and empty contact parts, are left out. Dates render as <c>Mar 2021 – Jun 2024</c>, or
/// <c>Mar 2021 – present</c> with no end (a bare year renders as itself; any other text as given). The posting URL is the
/// posting's <c>url</c>, else the job's <c>applyUrl</c>. Text is trimmed, a line's inner line breaks become spaces, line
/// endings are <c>\n</c>, there is no trailing whitespace, and the pack ends with one <c>\n</c>.
/// </summary>
public static partial class ApplicationRenderer
{
    public const string Separator = " · ";

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    [GeneratedRegex(@"\s*\r?\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    [GeneratedRegex("^([0-9]{4})-(0[1-9]|1[0-2])(-[0-9]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonth();

    public static string Render(ApplicationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var blocks = new List<string>();
        var (cv, letter, contact, job, fit) = (inputs.Cv, inputs.Letter, inputs.Contact, inputs.Job, inputs.Fit);
        var name = One(contact.Name);

        blocks.Add($"# Application: {One(job.Title)}, {One(job.Company)}");
        var url = One(inputs.PostingUrl);
        var review = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"> Fit {fit.Score} ({fit.Band}){Separator}{(url.Length == 0 ? "no URL" : url)}{Separator}Review before sending: Tevrin sends nothing.\n")
            .Append(CultureInfo.InvariantCulture, $"> Fact-checker warnings: {(inputs.Warnings.Count == 0 ? "none" : inputs.Warnings.Count.ToString(CultureInfo.InvariantCulture))}");
        foreach (var warning in inputs.Warnings)
        {
            var where = string.Join(' ', new[] { One(warning.StageId), One(warning.Path) }.Where(s => s.Length > 0));
            var claim = One(warning.Claim);
            review.Append(CultureInfo.InvariantCulture, $"\n> - {where}: {One(warning.Reason)}{(claim.Length == 0 ? string.Empty : $" (\"{claim}\")")}");
        }

        blocks.Add(review.ToString());
        blocks.Add("---");

        var header = new List<string> { $"# {name}" };
        if (One(cv.Headline) is { Length: > 0 } headline)
        {
            header.Add(headline);
        }

        var contactLine = string.Join(Separator, new[] { One(contact.Email), One(contact.Phone), One(contact.Location) }
            .Concat(contact.Links.Select(One))
            .Where(s => s.Length > 0));
        if (contactLine.Length > 0)
        {
            header.Add(contactLine);
        }

        blocks.Add(string.Join('\n', header));

        var summary = string.Join(' ', cv.Summary.Select(l => One(l.Text)).Where(t => t.Length > 0));
        if (summary.Length > 0)
        {
            blocks.Add("## Summary");
            blocks.Add(summary);
        }

        if (cv.Experience.Count > 0)
        {
            blocks.Add("## Experience");
            foreach (var role in cv.Experience)
            {
                var heading = $"### {One(role.Title)}, {One(role.Employer)}";
                var dates = Dates(role.Start, role.End);
                blocks.Add(dates.Length == 0 ? heading : heading + "\n" + dates);
                var bullets = role.Bullets.Select(b => One(b.Text)).Where(t => t.Length > 0).Select(t => "- " + t).ToList();
                if (bullets.Count > 0)
                {
                    blocks.Add(string.Join('\n', bullets));
                }
            }
        }

        if (cv.Education.Count > 0)
        {
            blocks.Add("## Education");
            blocks.Add(string.Join('\n', cv.Education.Select(e =>
            {
                var dates = Dates(e.Start, e.End);
                return $"- {One(e.Qualification)}, {One(e.Institution)}{(dates.Length == 0 ? string.Empty : $" ({dates})")}";
            })));
        }

        if (cv.Certifications.Count > 0)
        {
            blocks.Add("## Certifications");
            blocks.Add(string.Join('\n', cv.Certifications.Select(c =>
            {
                var issuer = One(c.Issuer);
                var date = Date(c.Date);
                return $"- {One(c.Name)}{(issuer.Length == 0 ? string.Empty : ", " + issuer)}{(date.Length == 0 ? string.Empty : $" ({date})")}";
            })));
        }

        var skills = string.Join(Separator, cv.Skills.Select(s => One(s.Name)).Where(s => s.Length > 0));
        if (skills.Length > 0)
        {
            blocks.Add("## Skills");
            blocks.Add(skills);
        }

        blocks.Add("---");
        blocks.Add("# Cover letter");
        blocks.Add(One(letter.Greeting));
        blocks.AddRange(letter.Paragraphs.Select(p => One(p.Text)).Where(t => t.Length > 0));
        blocks.Add(string.Join('\n', new[] { One(letter.SignOff), name }.Where(s => s.Length > 0)));

        return string.Join("\n\n", blocks.Where(b => b.Length > 0)) + "\n";
    }

    /// <summary>§4.82: <c>Mar 2021 – Jun 2024</c>, or <c>Mar 2021 – present</c> with no end; just the end with no start.</summary>
    public static string Dates(string? start, string? end)
    {
        var from = Date(start);
        var to = Date(end);
        if (from.Length == 0)
        {
            return to;
        }

        if (to.Length == 0)
        {
            return $"{from} – present";
        }

        return $"{from} – {to}";
    }

    /// <summary><c>2021-03</c> (or <c>2021-03-15</c>) → <c>Mar 2021</c>; anything else as given, trimmed.</summary>
    public static string Date(string? value)
    {
        var text = One(value);
        var match = YearMonth().Match(text);
        return match.Success
            ? $"{Months[int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) - 1]} {match.Groups[1].Value}"
            : text;
    }

    /// <summary>One line: trimmed, inner line breaks as single spaces.</summary>
    private static string One(string? text) => string.IsNullOrWhiteSpace(text) ? string.Empty : LineBreaks().Replace(text.Trim(), " ");
}
