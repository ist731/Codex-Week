using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexWeek {
    internal sealed class Limit {
        internal readonly int Remaining;
        internal readonly DateTimeOffset? Reset;
        internal readonly DateTimeOffset Checked;
        internal Limit(int value,DateTimeOffset? reset,DateTimeOffset now) {Remaining=value; Reset=reset; Checked=now;}
        internal bool Expired(DateTimeOffset now) {return Reset.HasValue && Reset.Value<=now;}
        internal bool Usable(DateTimeOffset now) {return !Expired(now) && (now-Checked).TotalSeconds>=-1 && (now-Checked).TotalMinutes<15;}

        internal static object Get(object obj,string key) {
            var map=obj as Dictionary<string,object>; object v;
            return map!=null && map.TryGetValue(key,out v) ? v : null;
        }
        internal static double? Number(object obj) {
            if(!(obj is int || obj is long || obj is decimal || obj is double)) return null;
            double n=Convert.ToDouble(obj,CultureInfo.InvariantCulture);
            return double.IsNaN(n)||double.IsInfinity(n) ? (double?)null:n;
        }
        internal static object Codex(object result){
            object many=Get(result,"rateLimitsByLimitId");
            object codex=Get(many,"codex");
            if(codex==null) codex=Get(result,"rateLimits");
            string id=Get(codex,"limitId") as string;
            if(!string.IsNullOrEmpty(id) && id!="codex") return null;
            return codex;
        }
        internal static Limit Parse(object result, DateTimeOffset now,int minutes=7*24*60){
            object codex=Codex(result);
            foreach(string window in new[]{"primary","secondary"}) {
                object bucket=Get(codex,window);
                if(Number(Get(bucket,"windowDurationMins"))!=minutes) continue;
                double? used=Number(Get(bucket,"usedPercent"));
                if(!used.HasValue) continue;
                int left=(int)Math.Round(Math.Min(100.0,Math.Max(0.0,100.0-used.Value)),MidpointRounding.AwayFromZero);
                double? stamp=Number(Get(bucket,"resetsAt"));
                DateTimeOffset? reset=null;
                if(stamp.HasValue && stamp>0 && stamp<253402300800.0)
                    reset=DateTimeOffset.FromUnixTimeSeconds((long)stamp.Value);
                var value=new Limit(left,reset,now);
                if(!value.Expired(now)) return value;
            }
            return null;
        }
    }

    internal sealed class Snapshot {
        internal Limit Weekly,FiveHour;
        internal string Balance;
        internal DateTimeOffset Checked;
        internal bool HasData {get{return HasLimit || Balance!=null;}}
        bool FreshBalance(DateTimeOffset now){
            return Balance!=null && (now-Checked).TotalSeconds>=-1 && (now-Checked).TotalMinutes<15;
        }
        static string ReadBalance(object result){
            var data=Limit.Get(Limit.Codex(result),"credits");
            if(true.Equals(Limit.Get(data,"unlimited"))) return "∞";
            string raw=Limit.Get(data,"balance") as string;
            decimal amount;
            if(raw==null || !System.Text.RegularExpressions.Regex.IsMatch(raw,@"\A[0-9]{1,14}(\.[0-9]{1,12})?\z") ||
               !decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amount))return null;
            if(amount>0 && amount<0.01m)return "<0,01";
            return amount.ToString("0.##",CultureInfo.GetCultureInfo("ru-RU"));
        }
        internal bool Both {get{return FiveHour!=null && Weekly!=null;}}
        internal bool HasLimit {get{return FiveHour!=null || Weekly!=null;}}
        internal bool Stale(DateTimeOffset now){
            return (Balance!=null && !FreshBalance(now)) || (Weekly!=null && !Weekly.Usable(now)) || (FiveHour!=null && !FiveHour.Usable(now));
        }
        internal Snapshot Cached(DateTimeOffset now){
            var cached=new Snapshot {
                Checked=Checked,Balance=FreshBalance(now)?Balance:null,
                Weekly=Weekly!=null && Weekly.Usable(now)?Weekly:null,
                FiveHour=FiveHour!=null && FiveHour.Usable(now)?FiveHour:null
            };
            return cached.HasData?cached:null;
        }
        internal DateTimeOffset NextCheck(DateTimeOffset normal){
            if(Balance!=null && Checked.AddMinutes(15)<normal) normal=Checked.AddMinutes(15);
            foreach(var item in new[]{FiveHour,Weekly}){
                if(item==null) continue;
                if(item.Reset.HasValue && item.Reset.Value<normal)normal=item.Reset.Value;
                var until=item.Checked.AddMinutes(15);
                if(until<normal)normal=until;
            }
            return normal;
        }
        internal int? Available;
        internal string CreditId, Account;
        internal DateTimeOffset? Expires;
        bool detailsProvided;
        internal bool CanReset { get {
            bool used=(Weekly!=null && Weekly.Remaining<100)||(FiveHour!=null && FiveHour.Remaining<100);
            return Available>0 && used && (CreditId!=null || (!detailsProvided && Account!=null));
        } }
        internal static Snapshot Parse(object result,DateTimeOffset now) {
            if(result==null) throw new IOException();
            var s=new Snapshot { Checked=now,Balance=ReadBalance(result),Weekly=Limit.Parse(result,now), FiveHour=Limit.Parse(result,now,300),
                Account=Limit.Get(result,"accountId") as string };
            if(string.IsNullOrWhiteSpace(s.Account)) s.Account=null;
            object summary=Limit.Get(result,"rateLimitResetCredits");
            double? count=Limit.Number(Limit.Get(summary,"availableCount"));
            if(count>=0 && count<=int.MaxValue && count.Value==Math.Truncate(count.Value)) s.Available=(int)count.Value;
            var rows=Limit.Get(summary,"credits") as object[];
            s.detailsProvided=Limit.Get(summary,"credits")!=null;
            if(rows!=null && s.Available>0) foreach(object row in rows) {
                if(Limit.Get(row,"status") as string!="available" ||
                   Limit.Get(row,"resetType") as string!="codexRateLimits") continue;
                string id=Limit.Get(row,"id") as string;
                if(string.IsNullOrWhiteSpace(id)) continue;
                double? t=Limit.Number(Limit.Get(row,"expiresAt"));
                if(!t.HasValue && Limit.Get(row,"expiresAt")!=null)continue;
                DateTimeOffset? expiry=null;
                if(t.HasValue){
                    if(t<=now.ToUnixTimeSeconds() || t>=253402300800.0) continue;
                    expiry=DateTimeOffset.FromUnixTimeSeconds((long)t.Value);
                }
                if(s.CreditId==null || (expiry.HasValue && (!s.Expires.HasValue || expiry<s.Expires))){
                    s.CreditId=id; s.Expires=expiry;
                }
            }
            return s;
        }
    }
    internal enum Outcome { Reset, Empty, Nothing, Changed, Unknown, Failed }
    internal sealed class ResetAttempt {
        internal readonly Snapshot Approved;
        readonly string key=Guid.NewGuid().ToString();
        int started;
        internal ResetAttempt(Snapshot s) { Approved=s; }
        static bool Changed(Limit current,Limit approved){
            if(current==null || approved==null)return current!=approved;
            return current.Reset!=approved.Reset || current.Remaining>approved.Remaining;
        }
        internal Outcome Apply(Func<string,object,object> call) {
            if(System.Threading.Interlocked.Exchange(ref started,1)!=0 || Approved==null || !Approved.CanReset) return Outcome.Failed;
            // Revalidate the exact credit and active account before any write.
            Snapshot current=Snapshot.Parse(call(Api.ReadMethod,null),DateTimeOffset.UtcNow);
            if(current.Available==0) return Outcome.Empty;
            if(!current.CanReset || current.Account!=Approved.Account ||
               current.Available!=Approved.Available || current.CreditId!=Approved.CreditId ||
               Changed(current.Weekly,Approved.Weekly) || Changed(current.FiveHour,Approved.FiveHour))
                return Outcome.Changed;
            var args=new Dictionary<string,object>{{"idempotencyKey",key}};
            if(current.CreditId!=null) args["creditId"]=current.CreditId;
            try{
                var response=call("account/rateLimitResetCredit/consume",args);
                switch(Limit.Get(response,"outcome") as string) {
                    case "alreadyRedeemed": case "reset": return Outcome.Reset;
                    case "noCredit": return Outcome.Empty;
                    case "nothingToReset": return Outcome.Nothing;
                    default: return Outcome.Unknown;
                }
            } catch {return Outcome.Unknown;} // Never retry a write on timeout.
        }
    }
    internal static class Api {
        internal const string ReadMethod="account/rateLimits/read";
        static string Client(){
            string folder=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string exe=Path.Combine(folder,@"Programs\OpenAI\Codex\bin\codex.exe");
            if(File.Exists(exe)) return exe;
            exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"OpenAI\Codex\bin\codex.exe");
            if(File.Exists(exe)) return exe;
            foreach(string part in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
                string dir=part.Trim().Trim('"');
                if(dir.Length<3 || dir[1]!=':' || dir[2]!='\u005c') continue;
                try {
                    string test=Path.Combine(dir,"codex.exe");
                    if(File.Exists(test)) return test;
                } catch(ArgumentException){}
            }
            throw new InvalidOperationException("Не найден Codex CLI");
        }
        static object Response(Process p, int id, Stopwatch elapsed) {
            var json=new JavaScriptSerializer();
            for(;;) {
                int ms=18000-(int)elapsed.ElapsedMilliseconds;
                if(ms<=0) throw new TimeoutException();
                Task<string> read=p.StandardOutput.ReadLineAsync();
                if(!read.Wait(ms)) throw new TimeoutException();
                string line=read.Result;
                if(line==null) throw new IOException();
                if(line.Length==0 || line[0]!='{') continue;
                object msg=json.DeserializeObject(line);
                if(Limit.Get(msg,"method")!=null || Limit.Number(Limit.Get(msg,"id"))!=id) continue;
                if(Limit.Get(msg,"error")!=null) throw new IOException();
                return Limit.Get(msg,"result");
            }
        }
        // Each read uses its own short-lived stdio connection. No listening
        // socket, account token, session file or stored conversation is needed.
        internal static Snapshot Read(bool details){
            return Connect(delegate(Func<string,object,object> call) {
                object result=call(ReadMethod,details?null:(object)new {excludeResetCreditDetails=true});
                return Snapshot.Parse(result,DateTimeOffset.UtcNow);
            });
        }
        internal static Outcome Redeem(ResetAttempt request){return Connect<Outcome>(request.Apply);}
        internal static UsageBook Profile(string expected){
            return Connect(delegate(Func<string,object,object> call){
                var account=Limit.Get(call(ReadMethod,new {excludeResetCreditDetails=true}),"accountId") as string;
                if(string.IsNullOrEmpty(expected)||expected!=account)throw new InvalidOperationException();
                var book=new UsageBook();
                try {book.Profile(call("account/usage/read",new {}));}
                catch(IOException) {book.Partial=true;}
                return book;
            });
        }
        static T Connect<T>(Func<Func<string,object,object>,T> work){
            var info=new ProcessStartInfo(Client(),"app-server --stdio"){
                UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)
            };
            var timer=Stopwatch.StartNew();
            using(var p=Process.Start(info)) {
                try{
                    p.BeginErrorReadLine();
                    p.StandardInput.AutoFlush=true;
                    p.StandardInput.WriteLine(@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""codex_week"",""title"":""Codex Week"",""version"":""1.7.5""}}}");
                    Response(p,1,timer);
                    p.StandardInput.WriteLine(@"{""method"":""initialized"",""params"":{}}");
                    int id=1;
                    return work(delegate(string method,object args){
                        var rpc=new Dictionary<string,object>{{"id",++id},{"method",method}};
                        if(args!=null) rpc["params"]=args;
                        timer.Restart();
                        p.StandardInput.WriteLine(new JavaScriptSerializer().Serialize(rpc));
                        return Response(p,id,timer);
                    });
                } finally {
                    try { p.StandardInput.Close(); } catch(IOException){}
                    try {if(!p.WaitForExit(1600)) p.Kill();} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
                }
            }
        }
    }
}
