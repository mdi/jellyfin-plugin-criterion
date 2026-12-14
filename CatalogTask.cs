using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
namespace Jellyfin.Plugin.Criterion;
public sealed record CatalogResult(DateTime CompletedUtc, int Films, int Added, int Removed, string Message);
public class CatalogTask(ITaskManager taskManager, ILogger<CatalogTask> log) : IScheduledTask
{
    public static CatalogResult? LastResult { get; private set; }
    private static string? resultPath;
    internal static void Restore(string path) { resultPath = path; try { if(File.Exists(path)) LastResult = JsonSerializer.Deserialize<CatalogResult>(File.ReadAllText(path)); } catch { } }
    public string Name => "Update Criterion Catalog";
    public string Key => "CriterionCatalogUpdate";
    public string Description => "Download and validate the Criterion catalog; optionally synchronize afterward.";
    public string Category => "Library";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => Array.Empty<TaskTriggerInfo>();
    private static string Clean(string s) => WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", " ")).Trim();
    private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
    private static HashSet<(string,int)> Keys(string path) {
        using var p = new TextFieldParser(path, Encoding.UTF8); p.SetDelimiters(","); p.HasFieldsEnclosedInQuotes=true;
        var h=p.ReadFields() ?? throw new InvalidDataException("Empty CSV");
        int t=Array.FindIndex(h,x=>x.Trim().Equals("title",StringComparison.OrdinalIgnoreCase)), y=Array.FindIndex(h,x=>x.Trim().Equals("year",StringComparison.OrdinalIgnoreCase));
        if(t<0||y<0) throw new InvalidDataException("Missing title/year columns");
        var keys=new HashSet<(string,int)>(); while(!p.EndOfData){var r=p.ReadFields()!; if(r.Length!=h.Length)throw new InvalidDataException("Malformed CSV"); if(int.TryParse(r[y],out int year)&&year>0&&!string.IsNullOrWhiteSpace(r[t]))keys.Add((r[t].Trim().ToUpperInvariant(),year));} return keys;
    }
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) {
        var s=Plugin.Instance!.Configuration;
        var path=Path.GetFullPath(s.CsvPath); var old=Keys(path);
        var uri=new Uri(s.CatalogUrl); if(uri.Scheme!="https" || uri.Host!="www.criterion.com" || uri.AbsolutePath!="/shop/browse/list" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.UserInfo)) throw new InvalidDataException("Use the unfiltered official HTTPS catalog URL.");
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(90)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CriterionJellyfinPlugin/1.3.0");
        using var response=await client.GetAsync(uri,cancellationToken); response.EnsureSuccessStatusCode();
        var html=await response.Content.ReadAsStringAsync(cancellationToken);
        if(html.Length>25_000_000)throw new InvalidDataException("Catalog response too large");
        var count=Regex.Match(Clean(html),@"\b([\d,]+)\s+Results\b",RegexOptions.IgnoreCase);
        if(!count.Success || !int.TryParse(count.Groups[1].Value.Replace(",",""),out int expected))throw new InvalidDataException("Cannot verify advertised catalog count");
        var lines=new List<string>{"spine,title,director,country,year,url"}; var seen=new HashSet<string>(); int rows=0;
        foreach(Match row in Regex.Matches(html,@"<tr\b[^>]*>(.*?)</tr\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline)){
            cancellationToken.ThrowIfCancellationRequested();
            var cells=Regex.Matches(row.Groups[1].Value,@"<td\b[^>]*>(.*?)</td\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline);
            if(cells.Count!=6)continue;
            var link=Regex.Match(cells[2].Groups[1].Value,@"href\s*=\s*['"" ]([^'""\s>]+)",RegexOptions.IgnoreCase);
            if(!link.Success || !Uri.TryCreate(uri,WebUtility.HtmlDecode(link.Groups[1].Value),out var film) || film.Host!=uri.Host || !film.AbsolutePath.StartsWith("/films/",StringComparison.Ordinal))continue;
            if(!seen.Add(film.AbsolutePath))continue; rows++;
            var values=cells.Cast<Match>().Select(c=>Clean(c.Groups[1].Value)).ToArray();
            if(!int.TryParse(values[5],out int year)||year<1880||year>DateTime.UtcNow.Year+3||string.IsNullOrWhiteSpace(values[2]))continue;
            lines.Add(string.Join(",",new[]{values[0],values[2],values[3],values[4],values[5],film.AbsoluteUri}.Select(Quote)));
        }
        if(rows!=expected || lines.Count<1000 || lines.Count-1<old.Count*.95)throw new InvalidDataException($"Incomplete catalog: {rows}/{expected} rows, {lines.Count-1} films; existing CSV unchanged");
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { await File.WriteAllLinesAsync(temp,lines,new UTF8Encoding(false),cancellationToken); var next=Keys(temp); if(next.Count<old.Count*.95 || old.Except(next).Count()>old.Count*.05)throw new InvalidDataException("Catalog differs too much; existing CSV unchanged"); cancellationToken.ThrowIfCancellationRequested(); File.Copy(path,path+".bak",true); File.Move(temp,path,true); LastResult=new(DateTime.UtcNow,next.Count,next.Except(old).Count(),old.Except(next).Count(),"Catalog updated"); if(resultPath!=null){try{File.WriteAllText(resultPath+".tmp",JsonSerializer.Serialize(LastResult));File.Move(resultPath+".tmp",resultPath,true);}catch(Exception e){log.LogWarning(e,"Criterion: cannot persist catalog result");}} log.LogInformation("Criterion catalog updated: {Result}",LastResult); } finally {if(File.Exists(temp))File.Delete(temp);}
        progress.Report(80);
        if(s.SyncAfterCatalog) taskManager.QueueScheduledTask<SyncTask>();
        progress.Report(100);
    }
}
