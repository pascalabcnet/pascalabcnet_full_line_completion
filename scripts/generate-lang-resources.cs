// Генерирует pascalabcnet/Localization/DefaultLang.resources на Linux/macOS.
//
// Повторяет Utils/DefaultLanguageResMaker/LanguageResMaker.pas из сабмодуля.
// Штатная цель MakeLangResFile в Localization.csproj использует Inputs с
// Windows-путём ("..\bin\Lng\Rus\**\*"): на Unix MSBuild не находит файлы,
// цель пропускается, и сборка с чистого checkout падает с CS1566.
//
// Запуск из корня репозитория:
//   dotnet run scripts/generate-lang-resources.cs
using System.Resources;
using System.Text;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var repoRoot = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
var submodule = Path.Combine(repoRoot, "pascalabcnet");
var langDir = Path.Combine(submodule, "bin", "Lng", "Rus");
var outputPath = Path.Combine(submodule, "Localization", "DefaultLang.resources");

if (!Directory.Exists(langDir))
    throw new DirectoryNotFoundException($"Language resource directory not found: {langDir}");

var files = Directory.GetFiles(langDir)
    .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
    .ToList();

var builder = new StringBuilder();
foreach (var file in files)
{
    builder.Append("\r\n\r\n//").Append(Path.GetFileName(file)).Append("\r\n%PREFIX%=\r\n");
    builder.Append(ReadFileToEnd(file));
}

var bytes = Encoding.GetEncoding(1251).GetBytes(builder.ToString());
using (var writer = new ResourceWriter(outputPath))
{
    writer.AddResource("DefaultLanguage", bytes);
    writer.Generate();
}

Console.WriteLine($"Generated {outputPath} ({bytes.Length} bytes from {files.Count} files)");

// Повторяет FilesOperations.ReadFileToEnd: readln + AppendLine, то есть
// переводы строк нормализуются в CRLF и в конце всегда есть CRLF.
static string ReadFileToEnd(string path)
{
    var text = File.ReadAllText(path).Replace("\r\n", "\n").Replace('\r', '\n');
    if (!text.EndsWith('\n'))
        text += "\n";
    return text.Replace("\n", "\r\n");
}
