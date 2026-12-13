using System.Text.Json;
using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Collections;
using MediaBrowser.Model.Tasks;
using Jellyfin.Data.Enums;
using Microsoft.Extensions.Logging;
namespace Jellyfin.Plugin.Criterion;
public sealed record ReportFilm(string Title, int Year, bool Matched);
public sealed record SyncReport(DateTime CompletedUtc, int LibraryMovies, int MatchedMovies, bool DryRun, ReportFilm[] Films);
public class SyncTask(ILibraryManager library, ICollectionManager collections, ILogger<SyncTask> log) : IScheduledTask
{
    public static SyncReport? LastReport { get; private set; }
    private static string? reportPath;
    internal static void RestoreReport(string path)
    {
        reportPath = path;
        try { LastReport = File.Exists(path) ? JsonSerializer.Deserialize<SyncReport>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { LastReport = null; }
    }
    private void SaveReport(SyncReport report)
    {
        LastReport = report;
        if (reportPath is null) return;
        var temp = reportPath + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(report));
            File.Move(temp, reportPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.LogWarning(ex, "Criterion: unable to persist report"); }
    }
    private const string CollectionName = "The Criterion Collection";
    public string Name => "Synchronize Criterion Collection";
    public string Key => "CriterionCollectionSync";
    public string Description => "Match local movies against the Criterion CSV.";
    public string Category => "Library";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => new[] { new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromDays(1).Ticks } };
    private static string Normalize(string? value) => string.Concat((value ?? "").Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit)).ToUpperInvariant();
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var settings = Plugin.Instance!.Configuration;
        using var parser = new TextFieldParser(settings.CsvPath, Encoding.UTF8);
        parser.SetDelimiters(","); parser.HasFieldsEnclosedInQuotes = true;
        var headers = parser.ReadFields() ?? throw new InvalidDataException("Empty CSV");
        int title = Array.FindIndex(headers, x => x.Trim().Equals("title", StringComparison.OrdinalIgnoreCase));
        int year = Array.FindIndex(headers, x => x.Trim().Equals("year", StringComparison.OrdinalIgnoreCase));
        if (title < 0 || year < 0) throw new InvalidDataException("CSV requires title and year columns");
        var catalog = new HashSet<(string, int)>();
        var titles = new Dictionary<(string, int), string>();
        while (!parser.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = parser.ReadFields()!;
            if (row.Length != headers.Length) throw new InvalidDataException("Invalid CSV row length");
            if (int.TryParse(row[year], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) && y > 0 && Normalize(row[title]).Length > 0) { var key = (Normalize(row[title]), y); catalog.Add(key); titles.TryAdd(key, row[title].Trim()); }
        }
        if (catalog.Count == 0) throw new InvalidDataException("No valid catalog entries");
        var movies = library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.Movie }, Recursive = true }).OfType<Movie>().ToArray();
        var matched = new HashSet<Guid>(); var found = new HashSet<(string,int)>();
        for (int i = 0; i < movies.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var movie = movies[i];
            if (movie.ProductionYear is int y)
            {
                foreach (var name in new[] { movie.Name, settings.OriginalTitles ? movie.OriginalTitle : null })
                {
                    var key = (Normalize(name), y);
                    if (catalog.Contains(key)) { matched.Add(movie.Id); found.Add(key); }
                    else if (settings.YearTolerance && key.Item1.Length > 0)
                    {
                        foreach (var offset in new[] { -1, 1 })
                        {
                            var candidate = (key.Item1, y + offset);
                            if (catalog.Contains(candidate)) { matched.Add(movie.Id); found.Add(candidate); }
                        }
                    }
                }
            }
            progress.Report(80.0 * (i + 1) / movies.Length);
        }
        log.LogInformation("Criterion: {Catalog} catalog keys, {Movies} library movies, {Matched} matches, dry run={DryRun}", catalog.Count, movies.Length, matched.Count, settings.DryRun);
        if (settings.LogMatches) foreach (var movie in movies.Where(m => matched.Contains(m.Id))) log.LogInformation("Criterion matched: {Title} ({Year}) [{Id}]", movie.Name, movie.ProductionYear, movie.Id);
        if (settings.LogUnmatched) foreach (var key in catalog.Except(found)) log.LogInformation("Criterion unmatched: {Title} ({Year})", key.Item1, key.Item2);
        void PublishReport() => SaveReport(new SyncReport(DateTime.UtcNow, movies.Length, matched.Count, settings.DryRun, titles.Select(x => new ReportFilm(x.Value, x.Key.Item2, found.Contains(x.Key))).OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Year).ToArray()));
        if (settings.DryRun || matched.Count == 0) { PublishReport(); progress.Report(100); return; }
        var boxes = library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.BoxSet }, Recursive = true }).OfType<BoxSet>().Where(x => string.Equals(x.Name, CollectionName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (boxes.Length > 1) throw new InvalidOperationException("Multiple Criterion collections exist; resolve duplicates first.");
        cancellationToken.ThrowIfCancellationRequested();
        if (boxes.Length == 0)
            await collections.CreateCollectionAsync(new CollectionCreationOptions { Name = CollectionName, IsLocked = true, ItemIdList = matched.Select(x => x.ToString("N")).ToArray() });
        else
            await collections.AddToCollectionAsync(boxes[0].Id, matched.ToArray());
        PublishReport();
        progress.Report(100);
    }
}
