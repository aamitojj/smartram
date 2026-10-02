using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace SmartRAM;

public sealed record RedRamAd(bool Enabled,string? Title,string? Text,string? ImageUrl,string? ClickUrl,string? Sponsor);
public sealed record RedRamUpdate(string? Version,string? InstallerUrl,string? Sha256,string? Notes,bool Required);
public sealed record RedRamRemoteConfig(RedRamUpdate? Update,RedRamAd? Ad);

public static class OnlineServices
{
    // Public, cache-friendly JSON endpoint. The app remains fully usable when this is unreachable.
    public const string ConfigUrl="https://raw.githubusercontent.com/aamitojj/redram-online/main/redram.json";
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(5)};
    static RedRamRemoteConfig? cache; static DateTime cacheAt;

    public static async Task<RedRamRemoteConfig?> FetchAsync(bool force=false,CancellationToken ct=default)
    {
        if(!force&&cache is not null&&DateTime.UtcNow-cacheAt<TimeSpan.FromMinutes(15))return cache;
        try{
            using var req=new HttpRequestMessage(HttpMethod.Get,ConfigUrl);
            req.Headers.UserAgent.ParseAdd("RED-RAM/"+CurrentVersion);
            using var res=await Http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
            if(!res.IsSuccessStatusCode)return null;
            await using var s=await res.Content.ReadAsStreamAsync(ct);
            cache=await JsonSerializer.DeserializeAsync<RedRamRemoteConfig>(s,new JsonSerializerOptions{PropertyNameCaseInsensitive=true},ct);
            cacheAt=DateTime.UtcNow;return cache;
        }catch{return null;}
    }
    public static string CurrentVersion=>typeof(OnlineServices).Assembly.GetName().Version?.ToString(3)??"0.0.0";
    public static bool IsNewer(string? remote)
    {
        if(!Version.TryParse(remote,out var r)||!Version.TryParse(CurrentVersion,out var c))return false;
        return r>c;
    }
    public static async Task<(bool Available,RedRamUpdate? Update,string Message)> CheckUpdateAsync(bool force=false,CancellationToken ct=default)
    {
        var cfg=await FetchAsync(force,ct);
        if(cfg is null)return(false,null,"Offline or update service unavailable. RED RAM continues to work offline.");
        if(cfg.Update is null||!IsNewer(cfg.Update.Version))return(false,cfg.Update,$"RED RAM {CurrentVersion} is up to date.");
        if(string.IsNullOrWhiteSpace(cfg.Update.InstallerUrl)||string.IsNullOrWhiteSpace(cfg.Update.Sha256))return(false,cfg.Update,"An update was announced but its installer metadata is incomplete.");
        return(true,cfg.Update,$"RED RAM {cfg.Update.Version} is available.");
    }
    public static async Task<string> DownloadVerifiedInstallerAsync(RedRamUpdate update,IProgress<double>? progress=null,CancellationToken ct=default)
    {
        if(string.IsNullOrWhiteSpace(update.InstallerUrl)||string.IsNullOrWhiteSpace(update.Sha256))throw new InvalidOperationException("Update metadata is incomplete.");
        var uri=new Uri(update.InstallerUrl,UriKind.Absolute);
        if(uri.Scheme!=Uri.UriSchemeHttps)throw new InvalidOperationException("Update download must use HTTPS.");
        string dir=Path.Combine(Path.GetTempPath(),"RED-RAM-Update");Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,$"RED-RAM-Setup-{update.Version}-x64.exe");
        using var res=await Http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);res.EnsureSuccessStatusCode();
        long total=res.Content.Headers.ContentLength??0,done=0;var buffer=new byte[1024*256];
        await using(var input=await res.Content.ReadAsStreamAsync(ct))
        await using(var output=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,buffer.Length,true)){
            int n;while((n=await input.ReadAsync(buffer,ct))>0){await output.WriteAsync(buffer.AsMemory(0,n),ct);done+=n;if(total>0)progress?.Report(done*100d/total);}
        }
        string hash=Convert.ToHexString(await SHA256.HashDataAsync(File.OpenRead(path),ct));
        if(!hash.Equals(update.Sha256.Replace(" ","").Replace("-",""),StringComparison.OrdinalIgnoreCase)){try{File.Delete(path);}catch{}throw new InvalidDataException("Downloaded update failed SHA-256 verification.");}
        return path;
    }
    public static void LaunchInstaller(string path)=>Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
}
