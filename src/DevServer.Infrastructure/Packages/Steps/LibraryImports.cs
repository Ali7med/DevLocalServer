using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// Reads whether the libraries beside a new one have everything it calls.
/// </summary>
/// <remarks>
/// An extension built against a later release of the same line loads nowhere: the program it goes
/// into starts without it and says so only in a log. What a file needs is written in the file, so it
/// is read before anybody turns the extension on.
/// </remarks>
internal static class LibraryImports
{
    /// <summary>The first function that <paramref name="file"/> calls and a library in <paramref name="folder"/> does not have.</summary>
    /// <returns>Null when nothing is missing, or when this is not a library that can be read.</returns>
    public static string? Missing(string file, string folder)
    {
        try
        {
            foreach (var (library, functions) in Imports(file))
            {
                var path = Path.Combine(folder, Path.GetFileName(library));

                // One that is not in the folder is part of Windows, which this does not judge.
                if (File.Exists(path) &&
                    Exports(path) is { Count: > 0 } offered &&
                    functions.FirstOrDefault(function => !offered.Contains(function)) is { } missing)
                {
                    return $"{library}: {missing}";
                }
            }
        }
        catch (BadImageFormatException)
        {
            // A script, or anything else that is not a library.
        }

        return null;
    }

    private static List<(string Library, List<string> Functions)> Imports(string file)
    {
        using var image = new PEReader(File.OpenRead(file));
        var found = new List<(string, List<string>)>();

        if (image.PEHeaders.PEHeader is not { Magic: PEMagic.PE32Plus, ImportTableDirectory: { Size: > 0 } table })
        {
            return found;
        }

        var entries = image.GetSectionData(table.RelativeVirtualAddress).GetReader();

        while (true)
        {
            var names = entries.ReadInt32();
            entries.ReadInt64();
            var library = entries.ReadInt32();
            var addresses = entries.ReadInt32();

            if (library == 0)
            {
                return found;
            }

            var functions = new List<string>();
            var list = image.GetSectionData(names != 0 ? names : addresses).GetReader();

            for (var entry = list.ReadInt64(); entry != 0; entry = list.ReadInt64())
            {
                // Negative is a number instead of a name, and says nothing that can be compared.
                if (entry > 0)
                {
                    functions.Add(Text(image, (int)entry + sizeof(short)));
                }
            }

            found.Add((Text(image, library), functions));
        }
    }

    private static HashSet<string> Exports(string file)
    {
        using var image = new PEReader(File.OpenRead(file));
        var found = new HashSet<string>(StringComparer.Ordinal);

        if (image.PEHeaders.PEHeader is not { ExportTableDirectory: { Size: > 0 } table })
        {
            return found;
        }

        var header = image.GetSectionData(table.RelativeVirtualAddress).GetReader();
        header.Offset = 24;
        var count = header.ReadInt32();
        header.ReadInt32();
        var names = image.GetSectionData(header.ReadInt32()).GetReader();

        for (var index = 0; index < count; index++)
        {
            found.Add(Text(image, names.ReadInt32()));
        }

        return found;
    }

    private static string Text(PEReader image, int address)
    {
        var reader = image.GetSectionData(address).GetReader();
        var text = new StringBuilder();

        for (var letter = reader.ReadByte(); letter != 0; letter = reader.ReadByte())
        {
            text.Append((char)letter);
        }

        return text.ToString();
    }
}
