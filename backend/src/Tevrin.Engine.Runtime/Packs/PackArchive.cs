using System.IO.Compression;
using System.Text;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-462: what a pack file holds, by its path (<see cref="PackArchive.Classify"/>).</summary>
public enum PackFileKind
{
    Manifest = 0,
    Agent = 1,
    Artifact = 2,
    Tool = 3,
    Rule = 4,
    Flow = 5,
    Pipeline = 6,

    /// <summary>FR-459, FR-462: a canvas pipeline's document (<c>pipelines/&lt;key&gt;.canvas.json</c>), exported when it
    /// doesn't compile so the user's work isn't lost, and imported back in <c>canvas</c> mode.</summary>
    Canvas = 7,
}

/// <summary>FR-462: one pack file read as UTF-8 text; <see cref="Key"/> is its file name without the extension.</summary>
public sealed record PackFile(string Path, PackFileKind Kind, string Key, string Text);

/// <summary>FR-462, §4.103: one problem with an upload, at the file (or zip entry) it is about.</summary>
public sealed record PackImportProblem(string Path, string Message);

/// <summary>FR-462: an uploaded file as received. <see cref="Bytes"/> may be cut off one byte past the largest size the
/// file's kind may have (the caller reads no more), which reads as too large.</summary>
public sealed record PackUpload(string Name, byte[] Bytes);

/// <summary>The files an upload holds and every problem found reading them.</summary>
public sealed record PackFileSet(IReadOnlyList<PackFile> Files, IReadOnlyList<PackImportProblem> Problems);

/// <summary>
/// FR-462, §4.103 (1.0.0): reads an upload (one <c>.zip</c>, or one or more single pack files) into UTF-8 text files, with
/// every check of §4.103: a zip ≤ 5 MB with ≤ 200 entries, each ≤ 2 MB uncompressed and ≤ 20 MB in total (sizes are
/// counted while inflating, never trusted from the headers, so a zip bomb stops at the cap); only the FR-462 paths and
/// extensions; UTF-8 text without NUL characters; no absolute paths, backslashes, <c>.</c>/<c>..</c> segments or symlinks.
/// Each file gets at most one problem here (the first check it fails), and every file is checked, so one upload reports
/// all of them. Pure over the bytes it is given.
/// </summary>
public static class PackArchive
{
    public const int MaxZipBytes = 5 * 1024 * 1024;
    public const int MaxEntries = 200;
    public const int MaxEntryBytes = 2 * 1024 * 1024;
    public const int MaxTotalBytes = 20 * 1024 * 1024;
    public const string ManifestPath = "tevrin-pack.yaml";
    public const string ZipExtension = ".zip";

    /// <summary>The folder and extension of each kind (FR-462), most specific extension first.</summary>
    public static IReadOnlyList<(PackFileKind Kind, string Folder, string Extension)> Layout { get; } =
    [
        (PackFileKind.Artifact, "artifacts", ".schema.json"),
        (PackFileKind.Tool, "tools", ".tool.json"),
        (PackFileKind.Rule, "rules", ".rule.yaml"),
        (PackFileKind.Flow, "flows", ".flow.yaml"),
        (PackFileKind.Pipeline, "pipelines", ".pipeline.yaml"),
        (PackFileKind.Canvas, "pipelines", ".canvas.json"),
        (PackFileKind.Agent, "agents", ".md"),
    ];

    private const int UnixFileTypeMask = 0xF000;
    private const int UnixSymlink = 0xA000;

    private const char ByteOrderMark = (char)0xFEFF;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads an upload: a single <c>.zip</c> is a whole pack; otherwise each file is a single pack file named by
    /// its file name (any folders in the name are ignored).</summary>
    public static PackFileSet Read(IReadOnlyList<PackUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        if (uploads.Count == 0)
        {
            return new PackFileSet([], [new PackImportProblem(string.Empty, "Choose a pack .zip or pack files to import.")]);
        }

        if (uploads.Count == 1 && IsZip(uploads[0].Name))
        {
            return ReadZip(uploads[0].Name, uploads[0].Bytes);
        }

        var files = new List<PackFile>();
        var problems = new List<PackImportProblem>();
        if (uploads.Count > MaxEntries)
        {
            return new PackFileSet([], [new PackImportProblem(string.Empty, $"Upload at most {MaxEntries} files at once.")]);
        }

        long total = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var upload in uploads)
        {
            var name = FileName(upload.Name);
            if (IsZip(name))
            {
                problems.Add(new PackImportProblem(name, "Upload a .zip on its own; it can't be mixed with other files."));
            }
            else if (Classify(name, inArchive: false) is not { } kind)
            {
                problems.Add(new PackImportProblem(name, UnknownType));
            }
            else if (!names.Add(name))
            {
                problems.Add(new PackImportProblem(name, "This file is uploaded twice."));
            }
            else if (upload.Bytes.Length > MaxEntryBytes)
            {
                problems.Add(new PackImportProblem(name, TooLarge));
            }
            else if ((total += upload.Bytes.Length) > MaxTotalBytes)
            {
                problems.Add(new PackImportProblem(name, "The files are larger than 20 MB together."));
            }
            else if (Decode(upload.Bytes) is { } text)
            {
                files.Add(new PackFile(name, kind.Kind, kind.Key, text));
            }
            else
            {
                problems.Add(new PackImportProblem(name, NotText));
            }
        }

        return new PackFileSet(files, problems);
    }

    /// <summary>Reads a pack zip (<paramref name="name"/> is the upload's name, the path of archive-wide problems).</summary>
    public static PackFileSet ReadZip(string name, byte[] zip)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(zip);
        var archiveName = FileName(name);
        if (zip.Length > MaxZipBytes)
        {
            return Failed(archiveName, "The zip is larger than 5 MB.");
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
            {
                return Failed(archiveName, $"The zip has {archive.Entries.Count} entries; a pack has at most {MaxEntries}.");
            }

            return ReadEntries(archive.Entries);
        }
        catch (InvalidDataException)
        {
            return Failed(archiveName, "The file isn't a valid zip.");
        }
    }

    /// <summary>
    /// FR-623 (1.1.0): a pack folder's files (an official pack's embedded folder), checked as a zip's entries are: each
    /// path one of the pack's (<see cref="Classify"/>, as in a zip), not twice, and within <see cref="MaxEntryBytes"/>.
    /// The files are text already, so the UTF-8 and size checks of an upload's bytes don't apply.
    /// </summary>
    public static PackFileSet ReadFolder(IEnumerable<Tevrin.Engine.Domain.Pipelines.PackFileText> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var read = new List<PackFile>();
        var problems = new List<PackImportProblem>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (PathProblem(file.Path) is { } pathProblem)
            {
                problems.Add(new PackImportProblem(file.Path, pathProblem));
            }
            else if (Classify(file.Path, inArchive: true) is not { } kind)
            {
                problems.Add(new PackImportProblem(file.Path, UnknownType));
            }
            else if (!paths.Add(file.Path))
            {
                problems.Add(new PackImportProblem(file.Path, "The folder has this path twice."));
            }
            else if (Encoding.UTF8.GetByteCount(file.Text) > MaxEntryBytes)
            {
                problems.Add(new PackImportProblem(file.Path, TooLarge));
            }
            else
            {
                read.Add(new PackFile(file.Path, kind.Kind, kind.Key, file.Text));
            }
        }

        return new PackFileSet(read, problems);
    }

    /// <summary>
    /// The kind and key of the file at <paramref name="path"/>: in a zip, <c>tevrin-pack.yaml</c> or
    /// <c>&lt;folder&gt;/&lt;key&gt;&lt;extension&gt;</c> of <see cref="Layout"/>; as a single file, just the name. <c>null</c> for
    /// any other path.
    /// </summary>
    public static (PackFileKind Kind, string Key)? Classify(string path, bool inArchive)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path == ManifestPath)
        {
            return (PackFileKind.Manifest, string.Empty);
        }

        var slash = path.IndexOf('/', StringComparison.Ordinal);
        var folder = slash < 0 ? null : path[..slash];
        var fileName = slash < 0 ? path : path[(slash + 1)..];
        if (inArchive != (folder is not null) || fileName.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var (kind, expectedFolder, extension) in Layout)
        {
            if (fileName.EndsWith(extension, StringComparison.Ordinal) && fileName.Length > extension.Length)
            {
                return !inArchive || folder == expectedFolder ? (kind, fileName[..^extension.Length]) : null;
            }
        }

        return null;
    }

    private const string UnknownType =
        "Unknown file type. A pack holds tevrin-pack.yaml, agents/*.md, artifacts/*.schema.json, tools/*.tool.json, rules/*.rule.yaml, flows/*.flow.yaml, pipelines/*.pipeline.yaml and pipelines/*.canvas.json.";

    private const string TooLarge = "The file is larger than 2 MB.";

    private const string NotText = "The file isn't UTF-8 text.";

    private static PackFileSet ReadEntries(IReadOnlyCollection<ZipArchiveEntry> entries)
    {
        var files = new List<PackFile>();
        var problems = new List<PackImportProblem>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        var totalExceeded = false;
        foreach (var entry in entries)
        {
            var path = entry.FullName;
            if (PathProblem(path) is { } pathProblem)
            {
                problems.Add(new PackImportProblem(path, pathProblem));
                continue;
            }

            if (((entry.ExternalAttributes >> 16) & UnixFileTypeMask) == UnixSymlink)
            {
                problems.Add(new PackImportProblem(path, "Symbolic links aren't allowed."));
                continue;
            }

            if (path.EndsWith('/'))
            {
                // A folder entry: only the pack's own folders.
                if (!Layout.Any(l => path == l.Folder + "/"))
                {
                    problems.Add(new PackImportProblem(path, UnknownType));
                }

                continue;
            }

            if (Classify(path, inArchive: true) is not { } kind)
            {
                problems.Add(new PackImportProblem(path, UnknownType));
                continue;
            }

            if (!paths.Add(path))
            {
                problems.Add(new PackImportProblem(path, "The zip has this path twice."));
                continue;
            }

            if (totalExceeded)
            {
                continue;
            }

            // The declared size is only a first check; the real one is counted while inflating.
            var bytes = entry.Length > MaxEntryBytes ? null : ReadCapped(entry, MaxEntryBytes);
            if (bytes is null)
            {
                problems.Add(new PackImportProblem(path, TooLarge));
                continue;
            }

            if ((total += bytes.Length) > MaxTotalBytes)
            {
                problems.Add(new PackImportProblem(path, "The zip's files are larger than 20 MB uncompressed; nothing after this file was read."));
                totalExceeded = true;
                continue;
            }

            if (Decode(bytes) is { } text)
            {
                files.Add(new PackFile(path, kind.Kind, kind.Key, text));
            }
            else
            {
                problems.Add(new PackImportProblem(path, NotText));
            }
        }

        return new PackFileSet(files, problems);
    }

    /// <summary>Why a zip entry's path isn't allowed: absolute, with a backslash, or with an empty, <c>.</c> or <c>..</c>
    /// segment.</summary>
    private static string? PathProblem(string path)
    {
        if (path.Length == 0)
        {
            return "An entry has no name.";
        }

        if (path.Contains('\\', StringComparison.Ordinal))
        {
            return "Paths use forward slashes; backslashes aren't allowed.";
        }

        if (path.StartsWith('/') || (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0])))
        {
            return "Absolute paths aren't allowed.";
        }

        var segments = path.TrimEnd('/').Split('/');
        if (segments.Any(s => s == ".."))
        {
            return "Paths can't contain '..'.";
        }

        return segments.Any(s => s.Length == 0 || s == ".") ? "Paths can't have empty or '.' segments." : null;
    }

    /// <summary>The entry's bytes, or <c>null</c> when it inflates to more than <paramref name="max"/> bytes or can't be
    /// read (e.g. encrypted or corrupt).</summary>
    private static byte[]? ReadCapped(ZipArchiveEntry entry, int max)
    {
        try
        {
            using var stream = entry.Open();
            var buffer = new byte[81_920];
            using var collected = new MemoryStream();
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                collected.Write(buffer, 0, read);
                if (collected.Length > max)
                {
                    return null;
                }
            }

            return collected.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The text of <paramref name="bytes"/> (a leading BOM dropped), or <c>null</c> when it isn't UTF-8 or holds
    /// a NUL character (a binary file).</summary>
    private static string? Decode(byte[] bytes)
    {
        try
        {
            var text = StrictUtf8.GetString(bytes);
            if (text.StartsWith(ByteOrderMark))
            {
                text = text[1..];
            }

            return text.Contains('\0', StringComparison.Ordinal) ? null : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string FileName(string name)
    {
        var cut = name.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? name : name[(cut + 1)..];
    }

    private static bool IsZip(string name) => name.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase);

    private static PackFileSet Failed(string path, string message) => new([], [new PackImportProblem(path, message)]);
}
