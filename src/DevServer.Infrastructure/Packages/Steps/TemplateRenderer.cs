using System.Text;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// Substitutes declared values into a shipped template and writes the result atomically.
/// </summary>
/// <remarks>
/// <para>
/// The file this produces is a configuration file a server reads at startup, so the two
/// ways it can go wrong are both silent. A placeholder left unresolved writes
/// <c>{dataDir}</c> into <c>my.ini</c> and the operation reports success; the failure
/// surfaces later as a database that will not start, with a message pointing at a
/// configuration file rather than at the declaration that produced it. A half-written
/// file does the same thing with worse symptoms. Both are refused here instead.
/// </para>
/// <para>
/// Substitution is a single pass rather than repeated <c>String.Replace</c> calls. With
/// replace-then-scan, a resolved value that itself contains braces — a path under a
/// directory the user named — would be re-examined as if it were template text and
/// reported as an unresolved placeholder. One pass never looks at what it wrote.
/// </para>
/// </remarks>
internal static class TemplateRenderer
{
    /// <summary>
    /// UTF-8 without a byte-order mark.
    /// </summary>
    /// <remarks>
    /// The BOM is why this is stated rather than defaulted. <c>php.ini</c> and
    /// <c>my.ini</c> are read by parsers that treat the three leading bytes as part of the
    /// first directive, so a BOM turns a correct file into one whose first setting is
    /// silently ignored.
    /// </remarks>
    private static readonly UTF8Encoding NoByteOrderMark = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Renders <paramref name="template"/>, reporting placeholders nothing resolved.
    /// </summary>
    /// <param name="template">The shipped template's text.</param>
    /// <param name="values">Resolved values, keyed by placeholder name without braces.</param>
    /// <param name="rendered">The rendered text. Incomplete when the result is false.</param>
    /// <param name="unresolved">Placeholder names no value resolved, in order of appearance.</param>
    /// <returns>True when every placeholder resolved.</returns>
    internal static bool TryRender(
        string template,
        IReadOnlyDictionary<string, string> values,
        out string rendered,
        out IReadOnlyList<string> unresolved)
    {
        var builder = new StringBuilder(template.Length);
        var missing = new List<string>();
        var index = 0;

        while (index < template.Length)
        {
            var open = template.IndexOf('{', index);

            if (open < 0)
            {
                builder.Append(template, index, template.Length - index);
                break;
            }

            var close = template.IndexOf('}', open + 1);
            var name = close < 0 ? null : template[(open + 1)..close];

            if (name is null || !IsPlaceholderName(name))
            {
                // A brace that does not open a placeholder is content. Templates are
                // configuration files, and treating every brace as a substitution would
                // make a whole class of legitimate syntax unwritable.
                builder.Append(template, index, open - index + 1);
                index = open + 1;
                continue;
            }

            builder.Append(template, index, open - index);

            if (values.TryGetValue(name, out var value))
            {
                builder.Append(value);
            }
            else if (!missing.Contains(name, StringComparer.Ordinal))
            {
                missing.Add(name);
            }

            index = close + 1;
        }

        rendered = builder.ToString();
        unresolved = missing;

        return missing.Count == 0;
    }

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="target"/> without ever leaving
    /// a partial file there.
    /// </summary>
    /// <remarks>
    /// Written beside the target and moved into place, because the move is the only step
    /// the file system performs atomically. A direct write interrupted by a full disk or a
    /// crash leaves a truncated configuration file where a valid one used to be, and
    /// repair — whose whole job is to rewrite this file — would then be the operation that
    /// destroyed it.
    /// </remarks>
    /// <param name="target">The absolute path to write.</param>
    /// <param name="content">The rendered text.</param>
    /// <param name="label">The step label, for the reported problem's component.</param>
    /// <param name="log">Where write failures are recorded.</param>
    /// <param name="cancellationToken">Stops before the file is moved into place.</param>
    /// <returns>Null when written; the reported problem otherwise.</returns>
    internal static async Task<Problem?> WriteAtomicallyAsync(
        string target,
        string content,
        string label,
        ILogger log,
        CancellationToken cancellationToken,
        byte[]? userSection = null)
    {
        var directory = Path.GetDirectoryName(target);

        if (string.IsNullOrEmpty(directory))
        {
            return Problem.Error(ProblemCodes.StepParameterInvalid, label, $"{target}: no parent directory");
        }

        var temporary = Path.Combine(
            directory,
            Path.GetFileName(target) + ".devserver-" + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(
                temporary, [.. NoByteOrderMark.GetBytes(content), .. userSection ?? []], cancellationToken)
                .ConfigureAwait(false);

            File.Move(temporary, target, overwrite: true);

            log.LogInformation("Rendered {Target} for step {Step}", target, label);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError(ex, "Could not write {Target} for step {Step}", target, label);
            Discard(temporary);

            return Problem.Error(
                ProblemCodes.StepTemplateWriteFailed,
                label,
                $"{target}: {ex.GetType().Name}");
        }
        catch (OperationCanceledException)
        {
            Discard(temporary);
            throw;
        }
    }

    /// <summary>Removes an abandoned temporary file, best effort.</summary>
    /// <param name="path">The temporary file that never reached its target.</param>
    private static void Discard(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving a stray temporary file behind is untidy; failing the step over it
            // would report a failure for an operation whose only fault is litter.
        }
    }

    /// <summary>True when the text between braces is a placeholder name.</summary>
    /// <param name="name">The text between a matched pair of braces.</param>
    /// <returns>Whether it should be treated as a substitution.</returns>
    private static bool IsPlaceholderName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }
}
