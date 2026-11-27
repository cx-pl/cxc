namespace CxCompiler.Model.Project;

public class CxProject
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Licence { get; set; } = string.Empty;
    public string Website { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public CxProjectType Type { get; set; }
    public List<string> Targets { get; set; } = [];
    public CxPackageSection Package { get; set; } = new();
    public List<string> Dependencies { get; set; } = [];
    public List<string> Feeds { get; set; } = [];
    public List<string> ProjectReferences { get; set; } = [];
    public List<CxModuleApiReference> ModuleApiReferences { get; set; } = [];
    public List<string> ModuleApiSearchPaths { get; set; } = [];
    public List<string> EffectMetadataReferences { get; set; } = [];
    public List<CxGeneratorReference> Generators { get; set; } = [];
    public Dictionary<string, NativeLibraryDependency> NativeLibraries { get; set; } =
        new(StringComparer.Ordinal);

    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public Dictionary<string, Dictionary<string, NativeLibraryDependency>> ReferencedNativeLibraries { get; } =
        new(StringComparer.Ordinal);

    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public List<string> ResolvedProjectDirectories { get; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public List<string> ResolvedProjectNames { get; } = [];

    private List<CompilationContext> _compilationContexts = new List<CompilationContext>();
    public IReadOnlyList<CompilationContext> CompilationContexts => _compilationContexts.AsReadOnly();
    private readonly List<CxModuleApiSource> _moduleApiSources = [];
    [System.Text.Json.Serialization.JsonIgnore]
    [YamlDotNet.Serialization.YamlIgnore]
    public IReadOnlyList<CxModuleApiSource> ModuleApiSources => _moduleApiSources.AsReadOnly();
    private readonly Dictionary<string, CxCompiler.Semantics.FunctionSymbol> _genericFunctionInstances = [];
    private readonly HashSet<string> _referencedGenericFunctionSpecializations =
        new(StringComparer.Ordinal);
    public IReadOnlyCollection<CxCompiler.Semantics.FunctionSymbol> GenericFunctionInstances =>
        _genericFunctionInstances.Values;
    private readonly Dictionary<string, (CxCompiler.Model.Types.NamedType Type,
        CxCompiler.Model.Types.ClassDeclaration Declaration)> _genericTypeInstances = [];
    private readonly HashSet<string> _referencedGenericTypeIdentities = new(StringComparer.Ordinal);
    internal IReadOnlySet<string> ReferencedGenericTypeIdentities => _referencedGenericTypeIdentities;
    public IReadOnlyCollection<(CxCompiler.Model.Types.NamedType Type,
        CxCompiler.Model.Types.ClassDeclaration Declaration)> GenericTypeInstances =>
        _genericTypeInstances.Values;

    internal void ClearGenericTypeInstances() => _genericTypeInstances.Clear();

    internal void AddGenericTypeInstance(CxCompiler.Model.Types.NamedType type,
        CxCompiler.Model.Types.ClassDeclaration declaration)
    {
        if (type.ConstructedIdentity is { } identity)
        {
            _genericTypeInstances.TryAdd(identity.CanonicalName, (type, declaration));
        }
    }

    internal void AddReferencedGenericTypeIdentity(string canonicalName) =>
        _referencedGenericTypeIdentities.Add(canonicalName);

    internal void ClearGenericFunctionInstances() => _genericFunctionInstances.Clear();

    internal void AddGenericFunctionInstance(CxCompiler.Semantics.FunctionSymbol symbol)
    {
        if (symbol.SpecializationName is { } name &&
            !_referencedGenericFunctionSpecializations.Contains(name))
        {
            _genericFunctionInstances.TryAdd(name, symbol);
        }
    }

    internal void AddReferencedGenericFunctionSpecialization(string name) =>
        _referencedGenericFunctionSpecializations.Add(name);

    internal bool HasReferencedGenericFunctionSpecialization(string name) =>
        _referencedGenericFunctionSpecializations.Contains(name);

    public static CxProject CreateDefaultApplicationProject(string name = "unnamed") => new()
    {
        Name = name,
        Version = "1.0",
        Type = CxProjectType.Executable,
    };

    public void AddCompilationContext(CompilationContext context)
    {
        if (context == null)
        {
            throw new InternalCompilerException("Compilation context cannot be null");
        }

        context.ProjectName ??= Name;
        _compilationContexts.Add(context);
    }

    public void AddModuleApiSource(string name, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(source);
        if (_moduleApiSources.Any(item => item.Name == name)) return;
        _moduleApiSources.Add(new CxModuleApiSource(name, source));
    }

    internal void AddReferencedCompilationContext(CompilationContext context, string projectName, bool syntheticCore = false)
    {
        var referenceContext = new CompilationContext
        {
            ProjectName = projectName,
            IsProjectReference = true,
            IsSyntheticCore = syntheticCore,
        };
        referenceContext.SetNamespace(context.Namespace);
        foreach (var import in context.Imports)
        {
            referenceContext.AddImport(import);
        }
        referenceContext.DeclarationScope.AddDeclarations(
            context.DeclarationScope.Declarations.ToArray());
        _compilationContexts.Add(referenceContext);
    }

    internal void RemoveSyntheticCoreContexts() => _compilationContexts.RemoveAll(context => context.IsSyntheticCore);
}

public sealed class CxGeneratorReference
{
    public string Id { get; set; } = string.Empty;
    public string Executable { get; set; } = string.Empty;
    public List<string> Arguments { get; set; } = [];
    public List<string> AdditionalFiles { get; set; } = [];
    public int TimeoutSeconds { get; set; } = 60;
}

public sealed class CxModuleApiReference
{
    public string ModuleName { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public bool SyntheticCore { get; set; }
}

public sealed record CxModuleApiSource(string Name, string Source);

public class CxPackageSection
{
    public string Root { get; set; } = ".";
    public List<string> Sources { get; set; } = [];
    public List<string> Binary { get; set; } = [];
    public List<string> Dependencies { get; set; } = [];
}
