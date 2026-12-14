using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using MediaBrowser.Model.Tasks;
namespace Jellyfin.Plugin.Criterion;
public sealed record CatalogResult(DateTime CompletedUtc, int Films, int Added, int Removed, string Message);
public sealed record CatalogUpload(string Csv);
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Criterion/Catalog")]
public class CatalogController(ITaskManager taskManager, ILogger<CatalogController> log) : ControllerBase
{
    private static readonly SemaphoreSlim Gate = new(1);
    public static CatalogResult? LastResult { get; private set; }
    private static string? resultPath;
    internal static void Restore(string path) { resultPath = path; try { if(System.IO.File.Exists(path)) LastResult = JsonSerializer.Deserialize<CatalogResult>(System.IO.File.ReadAllText(path)); } catch { } }
    private static HashSet<(string,int)> Keys(string path) {
        using var p = new TextFieldParser(path, new UTF8Encoding(false,true)); p.SetDelimiters(","); p.HasFieldsEnclosedInQuotes=true;
        var h=p.ReadFields() ?? throw new InvalidDataException("Empty CSV");
        int t=Array.FindIndex(h,x=>x.Trim().Equals("title",StringComparison.OrdinalIgnoreCase)), y=Array.FindIndex(h,x=>x.Trim().Equals("year",StringComparison.OrdinalIgnoreCase));
        if(t<0||y<0) throw new InvalidDataException("Missing title/year columns");
        var keys=new HashSet<(string,int)>();
        while(!p.EndOfData){var r=p.ReadFields()!; if(r.Length!=h.Length || string.IsNullOrWhiteSpace(r[t]))throw new InvalidDataException("Malformed CSV row or missing title"); if(string.IsNullOrWhiteSpace(r[y]))continue; if(!int.TryParse(r[y],out int year)||year<1880||year>DateTime.UtcNow.Year+3)throw new InvalidDataException("Invalid release year: "+r[y]); keys.Add((r[t].Trim().ToUpperInvariant(),year));} return keys;
    }
    [HttpPost]
    [RequestSizeLimit(24_000_000)]
    public async Task<IActionResult> Upload([FromBody] CatalogUpload upload, CancellationToken cancellationToken) {
        if(string.IsNullOrWhiteSpace(upload.Csv)||Encoding.UTF8.GetByteCount(upload.Csv)>5_000_000)return BadRequest(new {message="Select a nonempty CSV under 5 MB."});
        await Gate.WaitAsync(cancellationToken);
        string? temp=null;
        try {
            var s=Plugin.Instance!.Configuration;
            var path=Path.GetFullPath(s.CsvPath);
            var old=System.IO.File.Exists(path)?Keys(path):new HashSet<(string,int)>();
            temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            await System.IO.File.WriteAllTextAsync(temp,upload.Csv.TrimStart('\uFEFF'),new UTF8Encoding(false),cancellationToken);
            var next=Keys(temp);
            if(next.Count==0 || next.Count<old.Count*.95 || old.Except(next).Count()>old.Count*.05)throw new InvalidDataException("Catalog is empty or removes more than 5% of existing films; existing CSV unchanged.");
            cancellationToken.ThrowIfCancellationRequested();
            if(System.IO.File.Exists(path))System.IO.File.Copy(path,path+".bak",true);
            System.IO.File.Move(temp,path,true);
            LastResult=new(DateTime.UtcNow,next.Count,next.Except(old).Count(),old.Except(next).Count(),"Catalog uploaded");
            if(resultPath!=null){try{System.IO.File.WriteAllText(resultPath+".tmp",JsonSerializer.Serialize(LastResult));System.IO.File.Move(resultPath+".tmp",resultPath,true);}catch(Exception e){log.LogWarning(e,"Criterion: cannot persist catalog result");}}
            if(s.SyncAfterCatalog){try{taskManager.QueueScheduledTask<SyncTask>();}catch(Exception e){log.LogWarning(e,"Criterion: catalog saved but synchronization could not be queued");return Ok(LastResult with {Message="Catalog uploaded; synchronization could not be queued. Run it manually."});}}
            return Ok(LastResult);
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or MalformedLineException or DecoderFallbackException or InvalidDataException){log.LogWarning(e,"Criterion CSV upload rejected");return BadRequest(new {message=e.Message});}
        finally {try{if(temp!=null&&System.IO.File.Exists(temp))System.IO.File.Delete(temp);}finally{Gate.Release();}}
    }
}
