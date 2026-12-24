using Languages.Facade;
using PascalABCCompiler.Contracts.CodeCompletion;
using PascalABCCompiler.Contracts.Languages;
using System.Reflection;
using PascalABCCompiler.Contracts.Parsers;
using PascalABCCompiler.SyntaxTreeConverters;
using PascalABCCompiler.TreeConverter;

namespace FullLineCompletion.Tests.TestSupport;

/// <summary>
/// Регистрирует тестовый язык в LanguageProvider на время теста, чтобы
/// PromptBuilder мог получить информацию о языке по расширению файла.
/// </summary>
internal sealed class RegisteredLanguageScope : IDisposable
{
    private readonly ILanguage language;

    public RegisteredLanguageScope(ILanguage language)
    {
        this.language = language;
        LanguageProvider.Instance.Languages.Add(language);
    }

    public void Dispose()
    {
        LanguageProvider.Instance.Languages.Remove(language);
    }
}

internal sealed class FakeLanguage : ILanguage
{
    private readonly FakeLanguageInformation information;

    public FakeLanguage(
        string extension,
        IEnumerable<string> keywords,
        bool caseSensitive = false,
        string commentSymbol = "//",
        Func<string, int, LexicalContent>? getLexicalContent = null)
    {
        information = new FakeLanguageInformation(extension, keywords, caseSensitive, commentSymbol);
        LanguageIntellisenseSupport = FakeIntellisenseSupport.Create(
            getLexicalContent ?? ((_, _) => LexicalContent.Code));
    }

    public string Name => information.Name;
    public string Version => information.Version;
    public string Copyright => information.Copyright;
    public ILanguageInformation LanguageInformation => information;
    public ILanguageIntellisenseSupport LanguageIntellisenseSupport { get; }
    public IParser Parser => null!;
    public IDocParser DocParser => null!;
    public IEnumerable<ISyntaxTreeConverter> SyntaxTreeConverters => Array.Empty<ISyntaxTreeConverter>();
    public syntax_tree_visitor SyntaxTreeToSemanticTreeConverter => null!;
    public string[] FilesExtensions => information.FilesExtensions;
    public bool CaseSensitive => information.CaseSensitive;
    public string[] SystemUnitNames => information.SystemUnitNames;

    public void SetSemanticConstants()
    {
    }

    public void SetSyntaxTreeToSemanticTreeConverter()
    {
    }
}

public class FakeIntellisenseSupport : DispatchProxy
{
    private Func<string, int, LexicalContent> getLexicalContent = (_, _) => LexicalContent.Code;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(ILanguageIntellisenseSupport.GetLexicalContent))
            return getLexicalContent((string)args![0]!, (int)args[1]!);

        return targetMethod?.ReturnType.IsValueType == true
            ? Activator.CreateInstance(targetMethod.ReturnType)
            : null;
    }

    public static ILanguageIntellisenseSupport Create(Func<string, int, LexicalContent> handler)
    {
        var proxy = DispatchProxy.Create<ILanguageIntellisenseSupport, FakeIntellisenseSupport>();
        ((FakeIntellisenseSupport)(object)proxy).getLexicalContent = handler;
        return proxy;
    }
}

internal sealed class FakeLanguageInformation : ILanguageInformation
{
    public FakeLanguageInformation(
        string extension,
        IEnumerable<string> keywords,
        bool caseSensitive,
        string commentSymbol)
    {
        FilesExtensions = new[] { extension };
        CaseSensitive = caseSensitive;
        CommentSymbol = commentSymbol;
        KeywordsStorage = new FakeKeywords(keywords, caseSensitive);
    }

    public string Name => "FakeLanguage";
    public string Version => "1.0";
    public string Copyright => string.Empty;
    public bool CaseSensitive { get; }
    public string[] FilesExtensions { get; }
    public string[] SystemUnitNames => Array.Empty<string>();
    public bool SyntaxTreeIsConvertedAfterUsedModulesCompilation => false;
    public IKeywords KeywordsStorage { get; }
    public IReadOnlyDictionary<string, IDirectiveInfo> ValidDirectives { get; } = new Dictionary<string, IDirectiveInfo>();
    public string CommentSymbol { get; }
    public IReadOnlyDictionary<string, string> SpecialModulesAliases { get; } = new Dictionary<string, string>();
}

internal sealed class FakeKeywords : IKeywords
{
    public FakeKeywords(IEnumerable<string> keywords, bool caseSensitive = false)
    {
        var list = keywords.ToList();
        var comparer = caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        KeywordsForIntellisenseList = list;
        KeywordsForIntellisenseSet = new HashSet<string>(list, comparer);
        KeywordKinds = list.ToDictionary(keyword => keyword, _ => KeywordKind.None);
        Keywords = new HashSet<string>(list, comparer);
    }

    public ISet<string> Keywords { get; }
    public IDictionary<string, KeywordKind> KeywordKinds { get; }
    public ISet<string> KeywordsForIntellisenseSet { get; }
    public IList<string> KeywordsForIntellisenseList { get; }
    public IList<string> TypeKeywords { get; } = new List<string>();
    public ISet<string> KeywordsTreatedAsFunctions { get; } = new HashSet<string>();
    public int KeywordOrIDToken(string keyword) => 0;
}
