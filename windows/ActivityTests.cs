using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Web.Script.Serialization;
using CodexWeek;

class ActivityTests {
    public static void Run(Action<bool,string> check){
        var json=new JavaScriptSerializer();
        var profile=new UsageBook();
        profile.Profile(json.DeserializeObject("{\"dailyUsageBuckets\":[{\"startDate\":\"2025-01-03\",\"tokens\":7000000000},{\"startDate\":\"bad\",\"tokens\":17}]}"));
        DateTime day=new DateTime(2025,1,3);
        check(profile.Days.Count==1 && profile.Days[day]==7000000000,"profile int64");
        long noon=new DateTimeOffset(day.AddHours(12)).ToUnixTimeMilliseconds();
        ActivityReader.Merge(profile,new List<ActivityReader.Span>{
            new ActivityReader.Span{Start=noon-1000,End=noon+1500},
            new ActivityReader.Span{Start=noon,End=noon+2500}
        },new List<ActivityReader.Sample>{
            new ActivityReader.Sample{At=noon-1000,Reset=noon/1000+3600,Minutes=10080,Used=72},
            new ActivityReader.Sample{At=noon,Reset=noon/1000+3600,Minutes=10080,Used=78},
            new ActivityReader.Sample{At=noon,Reset=noon/1000+3600,Minutes=10080,Used=78},
            new ActivityReader.Sample{At=noon+1000,Reset=noon/1000+604801,Minutes=10080,Used=1}
        });
        var result=profile.Sum(day,day.AddDays(1),false);
        check(result.Millis==3500 && result.Time=="00:00:03","union spans");
        check(profile.Hours[day.AddHours(11)].Millis==1000 && profile.Hours[day.AddHours(12)].Millis==2500,"split at clock boundary");
        check(result.Week==7 && result.Reset.HasValue && !result.Five.HasValue,"dedup + reset");
        check(!profile.Sum(day,day.AddHours(1),true).Account.HasValue,"hourly never prorate");
        check(profile.Sum(day,day.AddDays(1),false).Tokens==7000000000,"one source only");
        var csv=ActivityPage.Csv(profile,day,day.AddDays(1),0);
        check(csv.Split('\n').Length==27 && csv.Contains("Итого") && !csv.Contains("7000000000"),"CSV by hour");
        var daily=ActivityPage.Csv(profile,day,day.AddDays(1),1);
        check(daily.Split('\n').Length==27 && daily.Contains("Итого;;7000000000;7000000000"),"day exports 24 local hours plus account total");
        check(ActivityPage.Csv(profile,day,day.AddDays(7),2).Split('\n').Length==10,"week exports days");
        var leap=new DateTime(2024,2,1);
        check(ActivityPage.Csv(profile,leap,leap.AddMonths(1),3).Split('\n').Length==32,"February leap day");
        check(ActivityPage.Csv(profile,leap,leap.AddYears(1),4).Split('\n').Length==15,"year exports months");
        var previous=profile.Hour(day.AddHours(-2));previous.Local=17;previous.Calls=1;
        var overlapping=profile.Hour(day.AddHours(2));overlapping.Local=100;overlapping.Calls=1;
        check(profile.Sum(day.AddDays(-1),day.AddDays(1),false).Tokens==7000000017,"only missing profile dates use local tokens");
        check(profile.Sum(day.AddHours(2),day.AddHours(3),true).Tokens==100,"hour reports local token count");
        var iso=new ActivityPage(profile,2,new DateTime(2020,1,1));
        check(iso.Cells.Length==53 && iso.Start==new DateTime(2019,12,30) && iso.End==new DateTime(2021,1,4),"53 weeks ISO year");
        var sample=new UsageBook();
        ActivityReader.Merge(sample,new List<ActivityReader.Span>(),new List<ActivityReader.Sample>{
            new ActivityReader.Sample{At=noon-1000,Reset=noon/1000,Minutes=300,Used=92},
            new ActivityReader.Sample{At=noon+1000,Reset=noon/1000+18000,Minutes=300,Used=3},
            new ActivityReader.Sample{At=noon+2000,Reset=noon/1000+18000,Minutes=300,Used=7}
        });
        var five=sample.Sum(day,day.AddDays(1),false);
        check(five.Reset==day.AddHours(12) && five.Five==7 && five.Week==null,"5 hour renewal is a separate series");
        for(int m=0;m<5;m++){
            var page=new ActivityPage(profile,m,day);
            check(page.Start<=day && page.End>day && page.Cells.Length<=page.Rows*page.Columns,"grid span");
        }
        var dir=Path.Combine(Path.GetTempPath(),"WeekEvents-"+Guid.NewGuid().ToString("N"));
        var file=Path.Combine(dir,"sessions","rollout-test.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        try {
            string head="{\"timestamp\":\"2025-01-03T03:01:00Z\",\"type\":\"session_meta\",\"payload\":{\"id\":\"a\",\"creator_account_id\":\"test\"}}\n";
            Func<int,string,string> evt=(s,t)=>"{\"timestamp\":\"2025-01-03T03:02:"+s+"Z\",\"type\":\"event_msg\",\"payload\":"+t+"}\n";
            string count=evt(16,"{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":100},\"last_token_usage\":{\"input_tokens\":80,\"output_tokens\":20,\"cached_input_tokens\":30,\"total_tokens\":100}}}");
            File.WriteAllText(file,head+evt(10,"{\"type\":\"task_started\",\"turn_id\":\"t\"}")+count+count+
                evt(20,"{\"type\":\"task_complete\",\"turn_id\":\"t\"}")+count.Substring(0,30),new UTF8Encoding(false));
            var reader=new ActivityReader();
            Func<string,Usage> read=id=>reader.Read(dir,id,new UsageBook(),CancellationToken.None).Sum(day.AddDays(-1),day.AddDays(2),true);
            check(read("other").Tokens==null,"account isolation");
            var u=read("test");
            check(u.Millis==10000 && u.Local==100 && u.Cached==30 && u.Calls==1,"read time and increments");
            File.AppendAllText(file,count.Substring(30).Replace("100","200"));
            check(read("test").Local==300 && read("test").Local==300,"partial line and cached log");
            Directory.CreateDirectory(Path.Combine(dir,"archived_sessions"));
            var copy=Path.Combine(dir,"archived_sessions","rollout-a.jsonl");
            File.Copy(file,copy);
            check(read("test").Local==300,"duplicate archived session");
            File.Delete(copy);
        } finally {
            if(File.Exists(file))File.Delete(file);
            Directory.Delete(dir,true);
        }
    }
}
