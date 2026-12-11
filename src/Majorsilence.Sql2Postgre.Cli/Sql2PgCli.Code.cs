using System.CommandLine;
using System.Text;
using System.Text.Json;
using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Model;

namespace Majorsilence.Sql2Postgre.Cli;

/// <summary><c>sql2pg code</c>: converts C# and VB.NET application code.</summary>
public sealed partial class Sql2PgCli
{
    private readonly Option<DirectoryInfo?> _codeOut = new("--out", "-o") { Description = "Where to write the converted files (the input tree is mirrored there)." };
    private readonly Option<bool> _inPlace = new("--in-place") { Description = "Rewrite the files where they are (keep them under version control)." };

    private Command CodeCommand()
    {
        var path = new Argument<string>("path") { Description = "A .cs/.vb file, a configuration file, a folder, a .csproj/.vbproj, or a .sln/.slnx." };
        var code = new Command("code", "Convert C# and VB.NET code from SQL Server (ADO.NET, Dapper, Dapper.Contrib, EF Core) to PostgreSQL (Npgsql).")
            { path, _codeOut, _inPlace, _source, _config, _targetVersion, _json };
        code.SetAction((p, ct) => Guarded(() => CodeAsync(p, p.GetValue(path)!, ct)));
        return code;
    }

    private async Task<int> CodeAsync(ParseResult p, string path, CancellationToken ct)
    {
        bool inPlace = p.GetValue(_inPlace);
        var outDir = p.GetValue(_codeOut);
        if (inPlace == (outDir is not null))
            throw new UsageException("Give either --out <folder> or --in-place.");
        var options = Options(p);
        Translation.Semantics.SemanticModel? model = null;
        if (p.GetValue(_source) is { } source)
            model = Translation.Semantics.SemanticModel.Build((await ReadSourceAsync(source, ct)).Database);
        else
            await output.WriteLineAsync("No --source: rewrites that depend on the converted schema (identity columns, procedure shapes) are reported, not made.");

        var (root, files) = CodeInput.Discover(path);
        var converter = new CodeConverter(new CodeConversionOptions(options, model));
        var texts = new List<(string Text, Encoding Encoding)>();
        var results = new List<CodeFileResult>();
        foreach (var file in files)
        {
            var (text, encoding) = await ReadTextAsync(file.FullPath, ct);
            texts.Add((text, encoding));
            results.Add(converter.ConvertFile(file.RelativePath, text));
        }

        // PostgresEfFunctions must be registered in OnModelCreating: convert the DbContext files of a
        // project again when another of its files uses the class.
        var efProjects = results.Where(r => r.Helpers.Contains(CodeHelpers.EfFunctions)).Select(r => CodeHelpers.ProjectFolder(root, r.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (efProjects.Count > 0)
        {
            var registering = new CodeConverter(new CodeConversionOptions(options, model, RegisterEfFunctions: true));
            for (int i = 0; i < files.Count; i++)
                if (!results[i].Helpers.Contains(CodeHelpers.EfFunctions) && texts[i].Text.Contains("DbContext", StringComparison.OrdinalIgnoreCase)
                    && efProjects.Contains(CodeHelpers.ProjectFolder(root, results[i].Path)))
                    results[i] = registering.ConvertFile(files[i].RelativePath, texts[i].Text);
        }

        // Code that uses vectors reads and writes them through pgvector's Npgsql plugin: its project
        // files (and a Directory.Packages.props above them) are converted again with the Pgvector package.
        var vectorProjects = results.Where(r => r.Helpers.Contains(CodeHelpers.SqlVector)).Select(r => CodeHelpers.ProjectFolder(root, r.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (vectorProjects.Count > 0)
        {
            var withPgvector = new CodeConverter(new CodeConversionOptions(options, model, AddPgvector: true));
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Count; i++)
            {
                if (!ProjectFiles.Is(files[i].RelativePath) || !ProjectFiles.Covers(files[i].RelativePath, vectorProjects))
                    continue;
                results[i] = withPgvector.ConvertFile(files[i].RelativePath, texts[i].Text);
                if (Path.GetExtension(files[i].RelativePath).EndsWith("proj", StringComparison.OrdinalIgnoreCase))
                    covered.Add(Path.GetDirectoryName(files[i].RelativePath) ?? "");
                if (results[i].Edits.Any(e => e.Replacement.Contains(ProjectFiles.Pgvector, StringComparison.Ordinal)))
                    await output.WriteLineAsync($"Added the {ProjectFiles.Pgvector} package to {files[i].RelativePath}: pgvector's Npgsql plugin, which the converted code uses for vectors.");
            }
            foreach (var folder in vectorProjects.Where(f => !covered.Contains(f)).Order(StringComparer.Ordinal))
                await output.WriteLineAsync($"The code in {(folder.Length == 0 ? "the input" : folder)} uses vectors: add the {ProjectFiles.Pgvector} package ({ProjectFiles.PgvectorVersion}, pgvector's Npgsql plugin) to its project.");
        }

        for (int i = 0; i < files.Count; i++)
        {
            string target = inPlace ? files[i].FullPath : Path.Combine(outDir!.FullName, files[i].RelativePath);
            if (inPlace && !results[i].Changed)
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, results[i].NewText, texts[i].Encoding, ct);
        }

        // Helper classes the converted code uses (PostgresBulkCopy): once per project folder and language.
        foreach (var (folder, language, helper) in results
                     .SelectMany(r => r.Helpers.Select(h => (Folder: CodeHelpers.ProjectFolder(root, r.Path), r.Language, Helper: h)))
                     .Distinct())
        {
            string relative = Path.Combine(folder, CodeHelpers.FileName(helper, language));
            string target = Path.Combine(inPlace ? root : outDir!.FullName, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, CodeHelpers.Source(helper, language), new UTF8Encoding(false), ct);
            await output.WriteLineAsync($"Added {relative}: {helper}, which the converted code uses.");
        }

        // The mssql_compat helpers the converted code calls (SQL in code, EF functions), to run once against the database.
        var compat = results.SelectMany(r => r.CompatFunctions).ToHashSet(StringComparer.Ordinal);
        if (compat.Count > 0)
        {
            string target = Path.Combine(inPlace ? root : outDir!.FullName, CodeHelpers.CompatScript);
            var script = new StringBuilder("-- Written by sql2pg code: the mssql_compat helpers the converted code calls. Run it once against the converted database.\n");
            foreach (var o in Postgres.SchemaConverter.CompatObjects(compat, options))
                script.Append(o.Sql).Append('\n');
            await File.WriteAllTextAsync(target, script.ToString(), new UTF8Encoding(false), ct);
            await output.WriteLineAsync($"Wrote {CodeHelpers.CompatScript}: the mssql_compat helpers the converted code calls ({string.Join(", ", compat.Order(StringComparer.Ordinal))}); run it once against the database.");
        }

        int changed = results.Count(r => r.Changed);
        await output.WriteLineAsync($"{results.Count} file(s) read from {root}; {changed} changed with {results.Sum(r => r.Edits.Count)} edit(s).");
        foreach (var r in results.Where(r => r.Diagnostics.Any(d => d.Severity != Severity.Info)))
        {
            await output.WriteLineAsync($"  {r.Path}: {r.Status}");
            foreach (var d in r.Diagnostics.Where(d => d.Severity != Severity.Info))
                await output.WriteLineAsync($"    {d.Code} {d.Severity} ({d.Span?.Line},{d.Span?.Column}): {d.Message}");
        }
        if (p.GetValue(_json) is { } json)
            await File.WriteAllTextAsync(json.FullName, JsonSerializer.Serialize(results.Select(r => new
            {
                path = r.Path, language = r.Language, status = r.Status,
                edits = r.Edits.Select(e => new { start = e.Span.Start, length = e.Span.Length, e.Replacement, e.Reason }),
                diagnostics = r.Diagnostics,
            }), ConversionOptions.Json), ct);
        return results.Any(r => r.Status == ObjectStatus.Manual) ? ExitCodes.CompletedWithProblems : ExitCodes.Success;
    }

    /// <summary>A file's text and its encoding, so it is written back the same way (a BOM stays a BOM).</summary>
    private static async Task<(string Text, Encoding Encoding)> ReadTextAsync(string path, CancellationToken ct)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path, ct);
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        string text = await reader.ReadToEndAsync(ct);
        var encoding = reader.CurrentEncoding;
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return (text, encoding is UTF8Encoding ? new UTF8Encoding(bom) : encoding);
    }
}
