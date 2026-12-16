using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CodexWeek {
    internal sealed class Release {
        internal readonly string VersionText, Digest;
        internal Release(string version,string hash){ VersionText=version; Digest=hash; }
        internal const string Base="https://github.com/ist731/Codex-Week/releases/";
        internal const string Manifest="latest/download/SHA256SUMS.txt";

        internal static Release Parse(byte[] bytes, Version current) {
            if(bytes.Length>4096)throw new InvalidDataException();
            var text=Encoding.ASCII.GetString(bytes);
            var match=Regex.Match(text,@"\A# Codex Week v([0-9]+\.[0-9]+\.[0-9]+)\n([0-9a-f]{64})  CodexWeek\.exe\n[0-9a-f]{64}  CodexWeek-macOS-universal\.zip\n# signature ([A-Za-z0-9+/=]+)\n\z");
            if(!match.Success)throw new InvalidDataException();
            var signature=Convert.FromBase64String(match.Groups[3].Value);
            var signed=Encoding.ASCII.GetBytes(text.Substring(0,text.IndexOf("# signature",StringComparison.Ordinal)));
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexWeek.Update.cer"))
            using(var reader=new BinaryReader(stream))
            using(var cert=new X509Certificate2(reader.ReadBytes((int)stream.Length)))
            using(var key=cert.GetRSAPublicKey()){
                if(!key.VerifyData(signed,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                    throw new InvalidDataException("Release signature mismatch");
            }
            var tag=match.Groups[1].Value;
            var version=new Version(tag+".0");
            if(version.ToString(3)!=tag || version.Major>65535 || version.Minor>65535 || version.Build>65535)
                throw new InvalidDataException();
            return version>current?new Release(tag,match.Groups[2].Value):null;
        }
        internal static byte[] Download(string path,int limit) {
            // Legacy .NET Framework hosts can default to TLS 1.0.
            if ((int)ServicePointManager.SecurityProtocol!=0)
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var url=new Uri(Base+path);
            for(int redirects=0;redirects<5;redirects++){
                if(url.Scheme!="https" || !url.IsDefaultPort || (url.Host!="github.com" &&
                    !url.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException();
                var request=(HttpWebRequest)WebRequest.Create(url);
                request.UserAgent="CodexWeek";
                request.Timeout=25000;request.ReadWriteTimeout=25000;
                request.AllowAutoRedirect=false;
                request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using(var reply=(HttpWebResponse)request.GetResponse()){
                    int code=(int)reply.StatusCode;
                    if(code>=300 && code<400){
                        url=new Uri(url,reply.Headers["Location"]);continue;
                    }
                    if(code!=200 || reply.ContentLength>limit)throw new InvalidDataException();
                    using(var body=reply.GetResponseStream())
                    using(var buffer=new MemoryStream()){
                        byte[] block=new byte[16384];int count;
                        while((count=body.Read(block,0,block.Length))>0){
                            if(buffer.Length+count>limit)throw new InvalidDataException();
                            buffer.Write(block,0,count);
                        }
                        return buffer.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
        internal static PendingUpdate Check(){
            var current=Assembly.GetExecutingAssembly().GetName().Version;
            var release=Parse(Download(Manifest,4096),current);
            if(release==null)return null;
            var file=Download("download/v"+release.VersionText+"/CodexWeek.exe",16*1024*1024);
            release.Verify(file);
            return new PendingUpdate(release,file);
        }
        internal void Verify(byte[] file){
            using(var sha=SHA256.Create()){
                var actual=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
                if(actual!=Digest)throw new InvalidDataException("Release file mismatch");
            }
        }
    }

    internal sealed class PendingUpdate {
        readonly Release release;
        readonly byte[] content;
        internal PendingUpdate(Release release,byte[] content){this.release=release;this.content=content;}
        internal static string Backup(string target,Guid id){return target+"."+id.ToString("N")+".previous";}
        internal static async Task RemoveBackupAsync(string target,Guid id){
            // The old instance releases the mutex before the CLR unmaps its EXE.
            // Only retry this update's backup, without blocking the new indicator.
            string old=Backup(target,id);
            for(int attempt=0;attempt<12;attempt++){
                await Task.Delay(Math.Min(1000,100 << Math.Min(attempt,4))).ConfigureAwait(false);
                try {
                    if(!File.Exists(old) || AssemblyName.GetAssemblyName(old).Name!="CodexWeek")return;
                    File.Delete(old);
                    return;
                } catch(IOException) {
                } catch(UnauthorizedAccessException) {
                } catch(BadImageFormatException) { return; }
            }
        }
        internal void Install(string target,Action<string,Guid> start){
            var id=Guid.NewGuid();
            var backup=Backup(target,id);
            var stage=target+"."+id.ToString("N")+".next";
            release.Verify(content);
            using(var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(content,0,content.Length);
            try {
                var metadata=AssemblyName.GetAssemblyName(stage);
                if(metadata.Name!="CodexWeek" || metadata.Version.ToString(3)!=release.VersionText)
                    throw new InvalidDataException("Incorrect application or version");
                File.Move(target,backup);
                try {
                    File.Move(stage,target);
                    release.Verify(File.ReadAllBytes(target));
                    start(target,id);
                } catch {
                    if(File.Exists(target) && !File.Exists(stage))File.Move(target,stage);
                    File.Move(backup,target);
                    throw;
                }
            } finally { if(File.Exists(stage))File.Delete(stage); }
        }
    }
}
