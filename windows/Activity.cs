using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace CodexWeek {
    // All intervals are half-open. Day keys follow the profile's calendar dates.
    internal sealed class Usage {
        internal long? Account;
        internal long Local,Input,Cached,Output,Reasoning,Millis,Calls,LocalOnly;
        internal double? Week,Five;
        internal DateTime? Reset;
        internal bool Confirmed;
        internal void Mark(DateTime time,bool exact){
            if(!Reset.HasValue || exact&&!Confirmed || Confirmed==exact && time<Reset){Reset=time;Confirmed=exact;}
        }
        internal long? Tokens {get{return Account.HasValue?Account+LocalOnly:(Calls==0?(long?)null:Local);}}
        internal void Add(Usage u) {
            if(u.Account.HasValue)Account=(Account??0)+u.Account;
            Local+=u.Local;Input+=u.Input;Cached+=u.Cached;Output+=u.Output;Reasoning+=u.Reasoning;
            Millis+=u.Millis;Calls+=u.Calls;
            if(u.Week.HasValue)Week=(Week??0)+u.Week;
            if(u.Five.HasValue)Five=(Five??0)+u.Five;
            if(u.Reset.HasValue)Mark(u.Reset.Value,u.Confirmed);
        }
        internal string Time {
            get {
                long t=Millis/1000;
                return string.Format("{0:00}:{1:00}:{2:00}",t/3600,t/60%60,t%60);
            }
        }
        internal string Limits {
            get {
                var a=new List<string>();
                if(Five.HasValue)a.Add("5 ч ≈ "+Five.Value.ToString("0.#",Dates.Ru)+" %");
                if(Week.HasValue)a.Add("Неделя ≈ "+Week.Value.ToString("0.#",Dates.Ru)+" %");
                return string.Join("    ",a);
            }
        }
    }

    internal sealed class UsageBook {
        internal readonly Dictionary<DateTime,long> Days=new Dictionary<DateTime,long>();
        internal readonly Dictionary<DateTime,Usage> Hours=new Dictionary<DateTime,Usage>();
        internal DateTime First=DateTime.Today;
        internal bool Partial;
        internal UsageBook DailyOnly(){
            var other=new UsageBook{First=First,Partial=Partial};
            foreach(var pair in Days)other.Days[pair.Key]=pair.Value;
            return other;
        }
        internal Usage Hour(DateTime local) {
            DateTime hour=local.Date.AddHours(local.Hour);
            Usage u;
            if(!Hours.TryGetValue(hour,out u))Hours[hour]=u=new Usage();
            if(hour<First)First=hour;
            return u;
        }
        internal Usage Sum(DateTime from,DateTime to,bool hourly){
            if(hourly && to==from.AddHours(1)){
                Usage cell;
                return Hours.TryGetValue(from,out cell)?cell:new Usage();
            }
            var stats=new Usage();
            foreach(var pair in Hours)if(pair.Key>=from && pair.Key<to){
                stats.Add(pair.Value);
                // Fill only whole days missing from the profile. Never count either source twice.
                if(!hourly && !Days.ContainsKey(pair.Key.Date))stats.LocalOnly+=pair.Value.Local;
            }
            if(!hourly)foreach(var pair in Days)
                if(pair.Key>=from && pair.Key<to)stats.Account=(stats.Account??0)+pair.Value;
            return stats;
        }
        internal void Profile(object result){
            var days=Limit.Get(result,"dailyUsageBuckets") as object[];
            if(days==null){Partial=true;return;}
            foreach(var d in days){
                DateTime date;
                double? n=Limit.Number(Limit.Get(d,"tokens"));
                if(n>=0 && n<=1e15 && n==Math.Truncate(n.Value) &&
                   DateTime.TryParseExact(Limit.Get(d,"startDate") as string,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date)){
                    Days[date]=(long)n;
                    if(date<First)First=date;
                }
            }
        }
    }

    internal sealed class ActivityReader {
        static string MarksFile(string account){
            string key;
            using(var sha=SHA256.Create())key=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(account))).Replace("-","");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexWeek","resets-"+key+".txt");
        }
        internal static void Record(string account,DateTimeOffset time){
            if(string.IsNullOrEmpty(account))return;
            try{
                string path=MarksFile(account);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path,time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)+"\n");
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static void ConfirmedMarks(string account,UsageBook book){
            try{
                string path=MarksFile(account);
                if(File.Exists(path))foreach(string line in File.ReadLines(path)){
                    long n;
                    if(long.TryParse(line,out n) && n>0 && n<4102444800){
                        DateTime date=DateTimeOffset.FromUnixTimeSeconds(n).LocalDateTime;
                        book.Hour(date).Mark(date,true);
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal sealed class Sample {
            internal long At,Reset;
            internal int Minutes;
            internal double Used;
        }
        internal sealed class Span {
            internal long Start,End;
        }
        // Cache parsed counters in RAM, never message bodies. Resume at the last complete newline.
        sealed class Log {
            internal string Session;
            internal long Offset,Size,Write,Total,Since;
            internal bool Valid;
            internal readonly UsageBook Book=new UsageBook();
            internal readonly List<Span> Spans=new List<Span>();
            internal readonly List<Sample> Rates=new List<Sample>();
            internal readonly Dictionary<string,long> Starts=new Dictionary<string,long>();
        }
        readonly Dictionary<string,Log> cache=new Dictionary<string,Log>();
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly byte[] block=new byte[262144],line=new byte[65536];
        string owner;

        static long Count(object obj,string field){
            double? n=Limit.Number(Limit.Get(obj,field));
            return n>0 && n<=1e15?(long)n:0;
        }
        static void Capture(Log log,object rate,long at) {
            double? used=Limit.Number(Limit.Get(rate,"used_percent"));
            long reset=Count(rate,"resets_at"),minutes=Count(rate,"window_minutes");
            if((minutes==300||minutes==10080) && used>=0 && used<=100 && reset>at/1000 && reset<253402300800)
                log.Rates.Add(new Sample{At=at,Reset=reset,Minutes=(int)minutes,Used=used.Value});
        }
        static string PrefixField(string data,string key) {
            string tag="\""+key+"\":\"";
            int i=data.IndexOf(tag,StringComparison.Ordinal);
            if(i<0)return null;
            i+=tag.Length;
            int end=data.IndexOf('"',i);
            return end>i ? data.Substring(i,end-i):null;
        }
        void Parse(Log log,int length,bool first){
            string head=Encoding.UTF8.GetString(line,0,Math.Min(length,first?2048:512));
            if(first){
                if(!head.Contains("\"type\":\"session_meta\""))return;
                log.Session=PrefixField(head,"id");
                log.Valid=!string.IsNullOrEmpty(log.Session) && PrefixField(head,"creator_account_id")==owner;
                DateTimeOffset birth;
                if(DateTimeOffset.TryParse(PrefixField(head,"timestamp"),CultureInfo.InvariantCulture,DateTimeStyles.None,out birth))
                    log.Since=birth.ToUnixTimeMilliseconds();
                return;
            }
            if(!head.Contains("\"type\":\"event_msg\""))return;
            int payload=head.IndexOf("\"payload\":{",StringComparison.Ordinal);
            if(payload<0)return;
            string type=PrefixField(head.Substring(payload),"type");
            bool tokens=type=="token_count";
            if(!tokens && type!="task_started" && type!="task_complete" && type!="turn_aborted")return;
            DateTimeOffset time;
            if(!DateTimeOffset.TryParse(PrefixField(head,"timestamp"),CultureInfo.InvariantCulture,DateTimeStyles.None,out time))return;
            long at=time.ToUnixTimeMilliseconds();
            if(at<log.Since || time.Year<2000 || time.Year>2100)return;
            if(!tokens){
                string id=PrefixField(head.Substring(payload),"turn_id");
                if(id==null)return;
                if(type=="task_started"){log.Starts[id]=at;return;}
                long start;
                if(log.Starts.TryGetValue(id,out start)){
                    log.Starts.Remove(id);
                    if(start<at)log.Spans.Add(new Span{Start=start,End=at});
                }
                return;
            }
            if(length>=line.Length)return;
            object evt;
            try {evt=Limit.Get(json.DeserializeObject(Encoding.UTF8.GetString(line,0,length)),"payload");}
            catch(ArgumentException){return;}catch(InvalidOperationException){return;}
            var limits=Limit.Get(evt,"rate_limits");
            var limitId=Limit.Get(limits,"limit_id") as string;
            if(string.IsNullOrEmpty(limitId)||limitId=="codex"){
                Capture(log,Limit.Get(limits,"primary"),at);Capture(log,Limit.Get(limits,"secondary"),at);
            }
            var info=Limit.Get(evt,"info");
            var last=Limit.Get(info,"last_token_usage");
            long total=Count(Limit.Get(info,"total_token_usage"),"total_tokens");
            if(total<=log.Total)return;
            long delta=total-log.Total;log.Total=total;
            long amount=Count(last,"total_tokens");
            if(amount==0)amount=delta;
            var hour=log.Book.Hour(time.LocalDateTime);
            hour.Local+=amount;hour.Calls++;
            hour.Input+=Count(last,"input_tokens");hour.Cached+=Count(last,"cached_input_tokens");
            hour.Output+=Count(last,"output_tokens");hour.Reasoning+=Count(last,"reasoning_output_tokens");
        }
        Log ReadFile(FileInfo file,CancellationToken cancel){
            Log log;
            long stamp=file.LastWriteTimeUtc.Ticks,size=file.Length;
            if(!cache.TryGetValue(file.FullName,out log) || size<log.Size || (size==log.Size && stamp!=log.Write))
                cache[file.FullName]=log=new Log();
            if(log.Size==size && log.Write==stamp)return log;
            using(var f=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan)){
                f.Position=log.Offset;
                int filled=0;
                while(f.Position<size){
                    cancel.ThrowIfCancellationRequested();
                    int n=f.Read(block,0,(int)Math.Min(block.Length,size-f.Position));
                    if(n==0)break;
                    for(int i=0;i<n;){
                        int end=Array.IndexOf(block,(byte)10,i,n-i);
                        int take=Math.Min((end<0?n:end)-i,line.Length-filled);
                        if(take>0)Buffer.BlockCopy(block,i,line,filled,take);
                        filled+=take;
                        if(end<0)break;
                        Parse(log,filled,log.Offset==0);filled=0;
                        if(!log.Valid)return log;
                        i=end+1;log.Offset=f.Position-n+i;
                    }
                }
            }
            log.Size=size;log.Write=stamp;
            return log;
        }
        static IEnumerable<FileInfo> Files(DirectoryInfo dir,int depth){
            if(!dir.Exists || (dir.Attributes&FileAttributes.ReparsePoint)!=0)yield break;
            foreach(var file in dir.EnumerateFiles("rollout-*.jsonl"))
                if((file.Attributes&FileAttributes.ReparsePoint)==0)yield return file;
            if(depth>0)foreach(var child in dir.EnumerateDirectories())
                foreach(var file in Files(child,depth-1))yield return file;
        }
        internal UsageBook Read(string home,string account,UsageBook profile,CancellationToken cancel){
            if(string.IsNullOrWhiteSpace(account))return profile;
            if(owner!=account){cache.Clear();owner=account;}
            var seen=new HashSet<string>();
            var paths=new HashSet<string>();
            var spans=new List<Span>();var samples=new List<Sample>();
            foreach(string dir in new[]{"sessions","archived_sessions"}){
                try{
                    foreach(var file in Files(new DirectoryInfo(Path.Combine(home,dir)),3)){
                        cancel.ThrowIfCancellationRequested();
                        paths.Add(file.FullName);
                        Log log;
                        try{log=ReadFile(file,cancel);}
                        catch(IOException){profile.Partial=true;continue;}
                        catch(UnauthorizedAccessException){profile.Partial=true;continue;}
                        if(!log.Valid || !seen.Add(log.Session))continue;
                        foreach(var p in log.Book.Hours)profile.Hour(p.Key).Add(p.Value);
                        spans.AddRange(log.Spans);samples.AddRange(log.Rates);
                    }
                } catch(IOException){profile.Partial=true;}catch(UnauthorizedAccessException){profile.Partial=true;}
            }
            foreach(string key in new List<string>(cache.Keys))if(!paths.Contains(key))cache.Remove(key);
            Merge(profile,spans,samples);
            return profile;
        }
        internal static void Merge(UsageBook book,List<Span> spans,List<Sample> samples){
            spans.Sort((a,b)=>a.Start.CompareTo(b.Start));
            long through=0;
            foreach(var span in spans){
                long t=Math.Max(through,span.Start);
                while(t<span.End){
                    var local=DateTimeOffset.FromUnixTimeMilliseconds(t).LocalDateTime;
                    long next=Math.Min(span.End,t+3600000-(local.TimeOfDay.Ticks/10000%3600000));
                    book.Hour(local).Millis+=next-t;
                    t=next;
                }
                through=Math.Max(through,t);
            }
            samples.Sort((a,b)=>a.At.CompareTo(b.At));
            // One high-water mark per account window across all concurrent chats.
            // A first reading without a baseline must not be attributed to that hour.
            foreach(int minutes in new[]{300,10080}){
                long reset=0,previous=0;
                double high=0;
                foreach(var s in samples){
                    if(s.Minutes!=minutes)continue;
                    if(reset>0 && s.Reset<reset && s.Used>=high)continue;
                    bool scheduled=reset>0 && reset*1000<=s.At && s.Reset!=reset;
                    bool drop=previous>0 && (s.Used+1.5<high || (s.Used==0 && high>0));
                    if(scheduled || drop){
                        var date=DateTimeOffset.FromUnixTimeMilliseconds(scheduled?reset*1000:s.At).LocalDateTime;
                        book.Hour(date).Mark(date,false);
                    }
                    if(drop && !scheduled){reset=s.Reset;high=0;}
                    if(s.Reset!=reset){
                        bool witnessed=scheduled &&
                            (s.Reset-minutes*60L)*1000>=previous-1000;
                        reset=s.Reset;high=witnessed?0:s.Used;previous=s.At;
                        if(!witnessed)continue;
                    }
                    previous=s.At;
                    if(s.Used<high)continue;
                    double change=s.Used-high;high=s.Used;
                    var h=book.Hour(DateTimeOffset.FromUnixTimeMilliseconds(s.At).LocalDateTime);
                    if(minutes==300)h.Five=(h.Five??0)+change;else h.Week=(h.Week??0)+change;
                }
            }
        }
    }
}
