using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using CodexWeek;
class Tests {
    static int checks;
    static void Check(bool good,string label) {if(!good) throw new Exception(label); ++checks;}
    static DateTimeOffset now=DateTimeOffset.FromUnixTimeSeconds(1760000000);
    static Limit Parse(string value){
        return Limit.Parse(new JavaScriptSerializer().DeserializeObject(value.Replace('\'','"')),now);
    }
    static string Week(string used) {return "{'windowDurationMins':10080,'usedPercent':"+used+",'resetsAt':1760500000}";}
    static string Single(string used) {return "{'rateLimits':{'primary':"+Week(used)+"}}";}
    [STAThread] static void Main(string[] args){
        if(args.Length==1 && args[0]=="--replace-test-copy"){ ReplaceTestCopy(); return; }
        if(args.Length==1 && args[0]=="--check-transport"){
            Console.WriteLine("Downloaded manifest bytes: "+Release.Download(Release.Manifest,4096).Length);
            return;
        }
        if(args.Length==1 && args[0]=="--check-release"){
            var manifest=Release.Download(Release.Manifest,4096);
            var release=Release.Parse(manifest,new Version(0,0,0,0));
            release.Verify(Release.Download("download/v"+release.VersionText+"/CodexWeek.exe",16*1024*1024));
            Console.WriteLine("Verified public release "+release.VersionText);return;
        }
        Bar.DpiAware();
        Limit first=Parse(Single("89"));
        Check(first.Remaining==11,"primary");
        Check(first.Reset.Value.ToUnixTimeSeconds()==1760500000,"reset");
        Check(Parse("{'rateLimits':{'primary':{'windowDurationMins':300,'usedPercent':92},'secondary':"+Week("32")+"}}").Remaining==68,"secondary");
        Check(Parse("{'rateLimitsByLimitId':{'other':{'primary':"+Week("66")+"},'codex':{'secondary':"+Week("90")+"}},'rateLimits':{'primary':"+Week("1")+"}}").Remaining==10,"bucket");
        Check(Parse("{'rateLimits':{'limitId':'other','primary':"+Week("99")+"}}")==null,"other");
        Check(Parse(Single("90").Replace("10080","300"))==null,"short");
        Check(Parse(Single("null"))==null,"missing");
        Check(Parse(Single("88").Replace("1760500000","1759999999"))==null,"expired");
        Check(Parse(Single("0")).Remaining==100 && Parse(Single("100")).Remaining==0,"boundary");
        Check(Parse(Single("120")).Remaining==0 && Parse(Single("-20")).Remaining==100,"clamp");
        Check(Parse("{}")==null && Parse("{'rateLimits':null}")==null,"empty");
        Check(Parse(Single("90.0")).Remaining==10,"decimal");
        Check(!first.Usable(now.AddMinutes(16)) && first.Usable(now.AddMinutes(10)),"stale");
        Check(Bar.FreeEdge(2210,1.25f,new List<Rectangle>{new Rectangle(2066,1380,141,60)})==2066,"neighbour");
        Check(Bar.FreeEdge(2210,1.25f,new List<Rectangle>())==2210,"tray");
        ResetTests();
        Boundaries();
        PlusTests();
        BalanceTests();
        UpdateTests();
        ActivityTests.Run(Check);
        Console.WriteLine("{0} tests passed",checks);
        if(Array.IndexOf(args,"--live")>=0) {
            var slot=Bar.Locate(true);
            if(slot!=null) Console.WriteLine("free edge {0}",slot.Edge);
            var detail=Api.Read(true);
            Console.WriteLine("Available {0}, selected {1}, valid until {2}",detail.Available,detail.CreditId!=null,detail.Expires);
            Limit limit=detail.Weekly;
            if(limit==null) throw new Exception("No weekly data.");
            Console.WriteLine("remaining {0}%, reset {1}",limit.Remaining,limit.Reset.Value.LocalDateTime);
            var basic=Api.Read(false);
            Console.WriteLine("Background read {0}%, count {1}, dual {2}",basic.Weekly.Remaining,basic.Available,basic.Both);
        }
    }
    static void UpdateTests(){
        var fixture=File.ReadAllBytes(@"..\release\test-manifest.txt");
        var current=new Version(0,0,0,0);
        var release=Release.Parse(fixture,current);
        Check(release.VersionText=="0.0.1","release version");
        release.Verify(new byte[]{97});
        Check(Release.Parse(fixture,new Version(0,0,1,0))==null,"same release");
        Check(Release.Parse(fixture,new Version(1,6,0,0))==null,"no downgrade");
        try{release.Verify(new byte[]{98});Check(false,"rejected hash");}catch(InvalidDataException){Check(true,"hash mismatch");}
        foreach(int i in new[]{0,14,33,144,233,568,fixture.Length-2}){
            var changed=(byte[])fixture.Clone();changed[i]^=1;
            try{Release.Parse(changed,current);Check(false,"tampered manifest");}
            catch(InvalidDataException){Check(true,"manifest refused");}
        }
        string folder=Path.Combine(Path.GetTempPath(),"WeekTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string target=Path.Combine(folder,"CodexWeek.exe");
        try{
            File.Copy(Assembly.GetExecutingAssembly().Location,target);
            using(var child=Process.Start(new ProcessStartInfo(target,"--replace-test-copy"){UseShellExecute=false,CreateNoWindow=true})){
                Check(child.WaitForExit(20000) && child.ExitCode==0,"running executable swap");
            }
            Check(AssemblyName.GetAssemblyName(target).Name=="CodexWeek","updated file installed");
            Check(Directory.GetFiles(folder,"*.previous").Length==1,"one backup");
            Guid id=Guid.NewGuid();
            var backup=PendingUpdate.Backup(target,id);
            File.Copy(target,backup);
            System.Threading.Tasks.Task cleanup;
            using(var locked=new FileStream(backup,FileMode.Open,FileAccess.Read,FileShare.Read)){
                cleanup=PendingUpdate.RemoveBackupAsync(target,id);
                Check(!cleanup.Wait(420) && File.Exists(backup),"locked backup retained for retry");
            }
            Check(cleanup.Wait(5000) && !File.Exists(backup),"cleanup after releasing the old EXE");
            Check(Directory.GetFiles(folder,"*.previous").Length==1,"unrelated backup untouched");
            File.Copy(Assembly.GetExecutingAssembly().Location,backup);
            Check(PendingUpdate.RemoveBackupAsync(target,id).Wait(2000) && File.Exists(backup),"foreign exe untouched");
        } finally {
            foreach(var file in Directory.GetFiles(folder))File.Delete(file);
            Directory.Delete(folder);
        }
        Console.WriteLine("Verified signed releases, downgrade prevention, rollback and running executable replacement.");
    }
    static void ReplaceTestCopy(){
        string target=Assembly.GetExecutingAssembly().Location;
        if(!Path.GetFileName(Path.GetDirectoryName(target)).StartsWith("WeekTest-") ||
           Path.GetFileName(target)!="CodexWeek.exe" || AssemblyName.GetAssemblyName(target).Name!="Tests")
            throw new Exception("Test requires a disposable copy");
        var file=File.ReadAllBytes("CodexWeek.exe");
        string digest;
        using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
        string version=AssemblyName.GetAssemblyName("CodexWeek.exe").Version.ToString(3);
        var update=new PendingUpdate(new Release(version,digest),file);
        try { update.Install(target,delegate{throw new ApplicationException("simulate failure");});Check(false,"launch rollback"); }
        catch(ApplicationException){Check(AssemblyName.GetAssemblyName(target).Name=="Tests","old copy restored");}
        update.Install(target,delegate(string path,Guid id){
            Check(File.Exists(PendingUpdate.Backup(target,id)) && path==target,"backup before restart");
        });
    }
    static void BalanceTests(){
        var json=new JavaScriptSerializer();
        Func<string,Snapshot> parse=text=>Snapshot.Parse(json.DeserializeObject(text.Replace('\'','"')),now);
        foreach(var pair in new[]{new[]{"47.50","47,5"},new[]{"0","0"},new[]{"0.001","<0,01"},
            new[]{"99.123","99,12"},new[]{"abc",null},new[]{"-1",null},new[]{"1e3",null},new[]{"",null}}){
            var s=parse("{'rateLimits':{'credits':{'balance':'"+pair[0]+"'}}}");
            Check(s.Balance==pair[1] && !s.CanReset && !s.HasLimit,"balance");
            Check((s.Cached(now.AddMinutes(2))!=null)==(pair[1]!=null),"short cache");
            Check(s.Cached(now.AddMinutes(15))==null,"balance expiry");
        }
        var unlimited=parse("{'rateLimitsByLimitId':{'codex':{'credits':{'unlimited':true}}},'rateLimitResetCredits':{'availableCount':3}}");
        Check(unlimited.Balance=="∞" && unlimited.Available==3 && !unlimited.CanReset,"separate reset count");
        Check(unlimited.Stale(now.AddMinutes(16)) && !unlimited.Stale(now.AddMinutes(1)),"freshness");
        Check(unlimited.NextCheck(now.AddHours(1))==now.AddMinutes(15),"expiry timer");
        Check(parse("{'rateLimits':{'limitId':'other','credits':{'balance':'10'}}}").Balance==null,"other balance");
        Check(parse("{'rateLimits':{'credits':{'hasCredits':false}}}").Balance==null,"missing balance");
    }
    static void PlusTests(){
        var json=new JavaScriptSerializer();
        string hours="{'windowDurationMins':300,'usedPercent':92,'resetsAt':1760000060}";
        Func<string,string,Snapshot> parse=delegate(string p,string s){
            string input="{'accountId':'A','rateLimitsByLimitId':{'codex':{'planType':'plus','primary':"+p+",'secondary':"+s+"}},'rateLimitResetCredits':{'availableCount':1}}";
            return Snapshot.Parse(json.DeserializeObject(input.Replace('\'','"')),now);
        };
        var dual=parse(hours,Week("32"));
        Check(dual.Both && dual.FiveHour.Remaining==8 && dual.Weekly.Remaining==68,"8% / 68%");
        var inverted=parse(Week("32"),hours);
        Check(inverted.FiveHour.Remaining==8 && inverted.Weekly.Remaining==68,"reverse order");
        Check(dual.NextCheck(now.AddMinutes(3))==now.AddMinutes(1),"5h deadline");
        Check(parse(hours,Week("10").Replace("1760500000","1760000030")).NextCheck(now.AddMinutes(3))==now.AddSeconds(30),"weekly deadline");
        Check(dual.Cached(now.AddSeconds(10)).Both && !dual.Cached(now.AddSeconds(10)).CanReset,"two offline values");
        var left=dual.Cached(now.AddMinutes(1));
        Check(!left.Both && left.Weekly.Remaining==68 && left.FiveHour==null,"week survives 5h expiry");
        Check(dual.Cached(now.AddMinutes(15))==null,"dual cache expires");
        Check(parse(hours,Week("0")).CanReset,"short limit only used");
        Check(!parse(hours.Replace("92","0"),Week("0")).CanReset,"both full");
        Check(parse(hours.Replace("92","100"),Week("32")).FiveHour.Remaining==0,"exhausted short limit");
        Check(parse("null",Week("32")).FiveHour==null,"single weekly");
        Check(parse(hours,"null").Weekly==null && parse(hours,"null").FiveHour.Remaining==8,"single short");
        Check(!parse("null","null").HasLimit,"both unavailable");
        Check(parse(hours.Replace("300","60"),Week("32")).FiveHour==null,"unrelated window");
        Check(Bar.FreeEdge(2000,1.25f,new List<Rectangle>{new Rectangle(1800,0,90,50)},130)==1800,"wide indicator");
        for(int i=0;i<=100;i++){
            var sample=parse(hours.Replace("92",i.ToString()),Week((100-i).ToString()));
            Check(sample.FiveHour.Remaining==100-i && sample.Weekly.Remaining==i,"independent values "+i);
        }
    }
    static void Boundaries(){
        var json=new JavaScriptSerializer();
        for(int used=0;used<=100;used++){
            string n=used.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Check(Parse(Single(n)).Remaining==100-used,"primary "+n);
            Check(Parse(Single(n).Replace("primary","secondary")).Remaining==100-used,"secondary "+n);
        }
        foreach(string value in new[]{"true","false","null","'12'","{}","[]"}){
            Check(Parse(Single(value))==null,"invalid percentage "+value);
        }
        Check(Parse(Single("12").Replace("1760500000","1760000000"))==null,"exact reset");
        Check(Parse(Single("12").Replace("1760500000","null")).Reset==null,"unknown reset");
        Check(!Parse(Single("12")).Usable(now.AddMinutes(15)),"precise stale threshold");
        Check(!Parse(Single("12")).Usable(now.AddSeconds(-120)),"clock reversal");
        Check(Bar.FreeEdge(2000,1.25f,new List<Rectangle>{new Rectangle(1800,0,95,50),new Rectangle(1900,0,99,50)})==1800,"two neighbours");
        Check(Bar.FreeEdge(2000,1.25f,new List<Rectangle>{new Rectangle(1000,0,300,50)})==2000,"far neighbour");
        string prefix="{'accountId':'A','rateLimits':{'primary':"+Week("89")+"},'rateLimitResetCredits':{'availableCount':1,'credits':";
        Func<string,Snapshot> credit=delegate(string rows){
            return Snapshot.Parse(json.DeserializeObject((prefix+rows+"}}").Replace('\'','"')),now);
        };
        string valid="[{'id':'one','resetType':'codexRateLimits','status':'available','expiresAt':1760500000}]";
        Check(credit("null").CanReset,"server with count only");
        Check(credit(valid).CanReset,"valid credit");
        Check(!credit("[]").CanReset,"inconsistent list");
        Check(!credit(valid.Replace("available","redeemed")).CanReset,"redeemed");
        Check(!credit(valid.Replace("available","redeeming")).CanReset,"redemption in progress");
        Check(!credit(valid.Replace("codexRateLimits","other")).CanReset,"unknown type");
        Check(!credit(valid.Replace("1760500000","1759999999")).CanReset,"expired");
        Check(!credit(valid.Replace("1760500000","'bad'")).CanReset,"bad expiry");
        Check(!credit(valid.Replace("'one'","null")).CanReset,"missing id");
        Check(credit(valid.Replace("1760500000","null")).CanReset,"no expiration");
    }
    static void ResetTests(){
        var json=new JavaScriptSerializer();
        string payload=("{'accountId':'A','rateLimits':{'primary':"+Week("89")+"},"+
           "'rateLimitResetCredits':{'availableCount':2,'credits':["+
           "{'id':'later','status':'available','resetType':'codexRateLimits','expiresAt':2111100000},"+
           "{'id':'earlier','status':'available','resetType':'codexRateLimits','expiresAt':2111000000},"+
           "{'id':'old','status':'redeemed','resetType':'codexRateLimits','expiresAt':2100000000}]}}").Replace('\'','"').Replace("1760500000","2100000000");
        object input=json.DeserializeObject(payload);
        Snapshot s=Snapshot.Parse(input,now);
        Check(s.CanReset && s.CreditId=="earlier" && s.Available==2,"expiry priority");
        foreach(var pair in new Dictionary<string,Outcome>{{"reset",Outcome.Reset},{"alreadyRedeemed",Outcome.Reset},{"nothingToReset",Outcome.Nothing},{"noCredit",Outcome.Empty},{"other",Outcome.Unknown},{"timeout",Outcome.Unknown}}){
            int writes=0; bool valid=false;
            Func<string,object,object> mock=delegate(string method,object args){
                if(method==Api.ReadMethod) return input;
                writes++;
                Guid guid;
                valid=method=="account/rateLimitResetCredit/consume" && (string)Limit.Get(args,"creditId")=="earlier" &&
                    Guid.TryParse((string)Limit.Get(args,"idempotencyKey"),out guid);
                if(pair.Key=="timeout")throw new TimeoutException();
                return new Dictionary<string,object>{{"outcome",pair.Key}};
            };
            var attempt=new ResetAttempt(s);
            Check(attempt.Apply(mock)==pair.Value && valid,"mock "+pair.Key);
            Check(attempt.Apply(mock)==Outcome.Failed && writes==1,"one dispatch");
        }
        foreach(string changed in new[]{payload.Replace("earlier","replacement"),payload.Replace("\"A\"","\"B\""),payload.Replace("89","0"),payload.Replace("Count\":2","Count\":1")}){
            int calls=0;
            var result=new ResetAttempt(s).Apply(delegate(string method,object args){calls++;return json.DeserializeObject(changed);});
            Check(result==Outcome.Changed && calls==1,"cancel on change");
        }
        Check(!Snapshot.Parse(json.DeserializeObject(payload.Replace("Count\":2","Count\":0")),now).CanReset,"empty");
        Check(!Snapshot.Parse(json.DeserializeObject(Single("89").Replace('\'','"')),now).CanReset,"unknown count");
    }
}
