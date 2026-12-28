using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace SoundSplitter;
internal sealed record ReleaseUpdate(Version Version,string Url,string Sha256);
internal static class Updater
{
    const string Repo="TheGrifer1337/Sound-Splitter";
    static readonly HttpClient http=new(){Timeout=TimeSpan.FromMinutes(8)};
    static Updater(){http.DefaultRequestHeaders.UserAgent.ParseAdd("SoundSplitter-Updater/1.0");}
    public static async Task<ReleaseUpdate?> Find()
    {
        using var response=await http.GetAsync("https://api.github.com/repos/"+Repo+"/releases/latest");
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var r=doc.RootElement;
        if(r.GetProperty("draft").GetBoolean()||r.GetProperty("prerelease").GetBoolean())return null;
        string tag=r.GetProperty("tag_name").GetString()??"";
        if(!Version.TryParse(tag.TrimStart('v'),out Version? version))return null;
        var current=Assembly.GetExecutingAssembly().GetName().Version??new Version(0,0,0);
        if(new Version(version.Major,version.Minor,Math.Max(0,version.Build))<=new Version(current.Major,current.Minor,Math.Max(0,current.Build)))return null;
        string filename="SoundSplitter-Setup-"+version+".exe";
        foreach(var asset in r.GetProperty("assets").EnumerateArray())
        {
            if(asset.GetProperty("name").GetString()!=filename)continue;
            string url=asset.GetProperty("browser_download_url").GetString()??"";
            if(url!="https://github.com/"+Repo+"/releases/download/"+tag+"/"+filename)continue;
            if(!asset.TryGetProperty("digest",out var h)||h.GetString() is not string digest||!digest.StartsWith("sha256:")||digest.Length!=71)
                throw new InvalidDataException("GitHub hat keine gültige SHA-256-Prüfsumme für den Installer geliefert.");
            return new(version,url,digest[7..]);
        }
        throw new FileNotFoundException("Kein passender Windows-x64-Installer im Release.");
    }
    public static async Task<string> Download(ReleaseUpdate update)
    {
        string dir=Path.Combine(Path.GetTempPath(),"SoundSplitter-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"SoundSplitter-Setup-"+update.Version+".exe");
        try {
            using var response=await http.GetAsync(update.Url,HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("Unsicherer Installer-Download.");
            await using(var stream=await response.Content.ReadAsStreamAsync())
            await using(var output=File.Create(file))
                await stream.CopyToAsync(output);
            await using var verify=File.OpenRead(file);
            string hash=Convert.ToHexString(await SHA256.HashDataAsync(verify));
            if(!hash.Equals(update.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Prüfsumme stimmt nicht überein.");
            return file;
        }catch{try{Directory.Delete(dir,true);}catch{}throw;}
    }
    public static void Install(string installer)
    {
        var info=new ProcessStartInfo(installer){UseShellExecute=true,Verb="runas",Arguments="/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS"};
        if(Process.Start(info)==null)throw new InvalidOperationException("Installer konnte nicht gestartet werden.");
    }
}
