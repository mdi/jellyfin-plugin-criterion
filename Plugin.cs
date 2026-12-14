using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
namespace Jellyfin.Plugin.Criterion;
public class Settings : BasePluginConfiguration
{
    [System.Xml.Serialization.XmlIgnore]
    public SyncReport? LastReport { get => SyncTask.LastReport; set { } }
    [System.Xml.Serialization.XmlIgnore]
    public CatalogResult? LastCatalogResult { get => CatalogController.LastResult; set { } }
    public bool SyncAfterCatalog { get; set; } = true;
    public string CsvPath { get; set; } = "/config/criterion.csv";
    public string MatchOverrides { get; set; } = "";
    public bool OriginalTitles { get; set; } = true;
    public bool StrictSync { get; set; } = false;
    public bool DryRun { get; set; } = true;
    public bool YearTolerance { get; set; } = false;
    public bool LogMatches { get; set; } = true;
    public bool LogUnmatched { get; set; } = false;
}
public class Plugin : BasePlugin<Settings>, IHasWebPages
{
    public Plugin(IApplicationPaths paths, IXmlSerializer serializer) : base(paths, serializer) { Instance = this; CatalogController.Restore(Path.Combine(paths.DataPath, "criterion-catalog-result.json")); SyncTask.RestoreReport(Path.Combine(paths.DataPath, "criterion-report.json")); }
    public static Plugin? Instance { get; private set; }
    public override string Name => "Criterion Collection";
    public override Guid Id => Guid.Parse("9c3d8fa2-17e2-4c0b-82d7-76b9292a6381");
    public IEnumerable<PluginPageInfo> GetPages() => new[] { new PluginPageInfo { Name = "CriterionCollection", EnableInMainMenu = true, DisplayName = Name, EmbeddedResourcePath = GetType().Namespace + ".config.html" } };
}
