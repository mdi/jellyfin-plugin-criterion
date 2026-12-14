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
public sealed record CollectionChange(string Title, int? Year, Guid Id);
public sealed record SyncReport(DateTime CompletedUtc, int LibraryMovies, int MatchedMovies, bool DryRun, ReportFilm[] Films, bool StrictSync = false, int? Added = null, int? Removed = null, int? Retained = null, CollectionChange[]? RemovedMovies = null);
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
        var providerKeys = new Dictionary<(string, string), HashSet<(string, int)>>();
        int imdb = Array.FindIndex(headers, x => x.Trim().Equals("imdb_id", StringComparison.OrdinalIgnoreCase));
        int tmdb = Array.FindIndex(headers, x => x.Trim().Equals("tmdb_id", StringComparison.OrdinalIgnoreCase));
        while (!parser.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = parser.ReadFields()!;
            if (row.Length != headers.Length) throw new InvalidDataException("Invalid CSV row length");
            if (string.IsNullOrWhiteSpace(row[title])) throw new InvalidDataException("Missing title");
            if (string.IsNullOrWhiteSpace(row[year])) continue;
            if (!int.TryParse(row[year], out var validYear) || validYear < 1880 || validYear > DateTime.UtcNow.Year + 3 || Normalize(row[title]).Length == 0) throw new InvalidDataException("Invalid catalog film");
            if (int.TryParse(row[year], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) && y > 0 && Normalize(row[title]).Length > 0) { var key = (Normalize(row[title]), y); catalog.Add(key); titles.TryAdd(key, row[title].Trim());
                foreach (var (provider, index) in new[] { ("Imdb", imdb), ("Tmdb", tmdb) })
                {
                    if (index < 0 || string.IsNullOrWhiteSpace(row[index])) continue;
                    var id = row[index].Trim().ToLowerInvariant();
                    if (!providerKeys.TryGetValue((provider, id), out var keys)) providerKeys[(provider, id)] = keys = new();
                    keys.Add(key);
                } }
        }
        if (catalog.Count == 0) throw new InvalidDataException("No valid catalog entries");
        var movies = library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.Movie }, Recursive = true }).OfType<Movie>().ToArray();
        var overrides = new Dictionary<Guid, (string, int)>();
        foreach (var line in (settings.MatchOverrides ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|', 3, StringSplitOptions.TrimEntries);
            if (parts.Length != 3 || !Guid.TryParse(parts[0], out var movieId) || !int.TryParse(parts[1], out var overrideYear) || Normalize(parts[2]).Length == 0 || !overrides.TryAdd(movieId, (Normalize(parts[2]), overrideYear)))
                throw new InvalidDataException("Invalid or duplicate override. Use movie ID | year | catalog title.");
        }
        var matched = new HashSet<Guid>(); var found = new HashSet<(string,int)>();
        for (int i = 0; i < movies.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var movie = movies[i];
            var candidates = new HashSet<(string, int)>();
            if (overrides.TryGetValue(movie.Id, out var manual) && catalog.Contains(manual)) candidates.Add(manual);
            else
            {
                foreach (var provider in new[] { "Imdb", "Tmdb" })
                    if (movie.ProviderIds.TryGetValue(provider, out var providerId) && !string.IsNullOrWhiteSpace(providerId) && providerKeys.TryGetValue((provider, providerId.Trim().ToLowerInvariant()), out var keys)) candidates.UnionWith(keys);
            }
            if (candidates.Count == 1) { matched.Add(movie.Id); found.UnionWith(candidates); }
            else if (candidates.Count > 1) throw new InvalidDataException("Conflicting catalog provider IDs for " + movie.Name);
            else if (movie.ProductionYear is int y)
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
        var boxes = library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.BoxSet }, Recursive = true }).OfType<BoxSet>().Where(x => string.Equals(x.Name, CollectionName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (boxes.Length > 1) throw new InvalidOperationException("Multiple Criterion collections exist; resolve duplicates first.");
        var box = boxes.SingleOrDefault();
        var members = box?.GetLinkedChildren().OfType<Movie>().ToArray() ?? Array.Empty<Movie>();
        var existing = members.Select(m => m.Id).ToHashSet();
        var additions = matched.Except(existing).ToArray();
        var removals = settings.StrictSync ? members.Where(m => !matched.Contains(m.Id)).DistinctBy(m => m.Id).ToArray() : Array.Empty<Movie>();
        if (settings.StrictSync && (movies.Length == 0 || matched.Count == 0 || members.Any(m => !movies.Any(x => x.Id == m.Id))))
            throw new InvalidOperationException("Strict synchronization blocked: empty matches or incomplete library enumeration.");
        if (settings.StrictSync && LastReport is { } previous && catalog.Count < previous.Films.Length * .95)
            throw new InvalidOperationException("Strict synchronization blocked: catalog shrank by more than 5% since last report.");
        cancellationToken.ThrowIfCancellationRequested();
        if (!settings.DryRun)
        {
            if (box is null && additions.Length > 0)
                await collections.CreateCollectionAsync(new CollectionCreationOptions { Name = CollectionName, IsLocked = true, ItemIdList = additions.Select(x => x.ToString("N")).ToArray() });
            else if (box is not null)
            {
                if (additions.Length > 0) await collections.AddToCollectionAsync(box.Id, additions);
                cancellationToken.ThrowIfCancellationRequested();
                if (removals.Length > 0) await collections.RemoveFromCollectionAsync(box.Id, removals.Select(m => m.Id).ToArray());
            }
        }
        log.LogInformation("Criterion: {Added} additions, {Removed} removals, strict={Strict}, dry run={DryRun}", additions.Length, removals.Length, settings.StrictSync, settings.DryRun);
        SaveReport(new SyncReport(DateTime.UtcNow, movies.Length, matched.Count, settings.DryRun, titles.Select(x => new ReportFilm(x.Value, x.Key.Item2, found.Contains(x.Key))).OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Year).ToArray(), settings.StrictSync, additions.Length, removals.Length, existing.Count - removals.Length, removals.Select(m => new CollectionChange(m.Name, m.ProductionYear, m.Id)).OrderBy(m => m.Title).ToArray()));
        progress.Report(100);
    }
}
