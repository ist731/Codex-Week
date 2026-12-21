using System;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using CodexWeek;
using Appearance=CodexWeek.Appearance;
class InterfaceTests {
    [STAThread] static void Main(string[] args){
        Bar.DpiAware(); Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        foreach(float f in new[]{1f,1.25f,1.5f,2f}) {
            using(var fly=new Flyout(true)){
                var now=DateTimeOffset.Now;
                var slot=new Bar.Slot{Taskbar=new Rectangle(0,1380,2560,60),Scale=f};
                var data=new Snapshot {Weekly=new Limit(10,now.AddDays(6),now),Available=1,Account="TEST",CreditId="TEST",Expires=now.AddDays(10)};
                fly.Data=data;fly.Updated=now;
                var anchor=new Rectangle(500,1380,61,40);
                int hits=0,accepted=0;
                fly.Reload+=delegate{hits++;};
                fly.Commit+=delegate{accepted++;};
                fly.RequestReset+=delegate{fly.Confirming=true;};
                fly.CancelReset+=delegate{fly.Confirming=false;};
                fly.LayoutAt(anchor,slot,false);
                fly.Opacity=0;
                fly.Show();
                CheckRim(fly,anchor,slot);
                TestPlus(fly,f,anchor,slot);
                TestSettings(fly,f,anchor,slot);
                fly.Data=data;fly.Updated=now;fly.Expanded=false;fly.LayoutAt(anchor,slot,false);
                fly.RefreshButton.PerformClick();
                if(hits!=1 || fly.ResetButton.Visible || fly.AcceptChoice.Visible)throw new Exception("compact actions");
                if(f==1.25f) Capture(fly,"Compact");
                fly.Expanded=true;
                fly.LayoutAt(anchor,slot,false);
                if(f==1.25f)Capture(fly,"Main");
                if(fly.ResetButton.Text.IndexOf("Доступно 1",StringComparison.Ordinal)<0)throw new Exception("missing count");
                fly.ResetButton.PerformClick();
                if(!fly.Confirming || accepted!=0) throw new Exception("premature commit");
                fly.LayoutAt(anchor,slot,false);
                if(f==1.25f || f==1)Capture(fly,"Confirm"+(int)(100*f));
                fly.BackButton.PerformClick();
                if(fly.Confirming || accepted!=0)throw new Exception("cancel");
                fly.LayoutAt(anchor,slot,false);
                fly.ResetButton.PerformClick();
                fly.LayoutAt(anchor,slot,false);
                fly.AcceptChoice.PerformClick();
                if(accepted!=1)throw new Exception("confirmation missing");
                fly.Confirming=false;
                fly.Notice="Нет подтверждения от Codex. Проверьте остаток перед повтором.";
                fly.Data=new Snapshot{Weekly=new Limit(100,now.AddDays(1),now),Available=0};
                fly.LayoutAt(anchor,slot,true);
                if(fly.ResetButton.Enabled)throw new Exception("empty inventory");
                if(f==1.25f)Capture(fly,"Status");
                fly.Notice="";
                fly.Data=null;
                fly.Error="Нет связи с Codex";
                fly.LayoutAt(anchor,slot,false);
                if(f==1.25f)Capture(fly,"Offline");
                fly.Busy=true;
                fly.LayoutAt(anchor,slot,false);
                fly.RefreshButton.PerformClick();
                if(hits!=1 || fly.ResetButton.Enabled)throw new Exception("busy lock");
                if(!fly.RefreshButton.Spinning)throw new Exception("no animation during refresh");
                float phase=fly.RefreshButton.Angle;
                System.Threading.Thread.Sleep(125);
                Application.DoEvents();
                if(Math.Abs(fly.RefreshButton.Angle-phase)<20)throw new Exception("arrow did not rotate");
                if(f==1.25f)Capture(fly,"Loading");
                fly.Hide();
                if(fly.RefreshButton.Spinning)throw new Exception("background animation");
                fly.Show();
                if(!fly.RefreshButton.Spinning)throw new Exception("missing animation on reopen");
                fly.Busy=false;fly.LayoutAt(anchor,slot,false);
                if(fly.RefreshButton.Spinning || fly.RefreshButton.Angle!=0)throw new Exception("animation did not stop");
                using(var blank=Paint.Meter(f,null,false,false))
                using(var zero=Paint.Meter(f,0,false,false)){
                    if(blank.Width!=Paint.Px(16,f)+2*Paint.Px(8,f) || zero.Width<=blank.Width)throw new Exception("No data should be icon only");
                }
                using(var meter=Paint.Meter(f,14,false,true)){
                    if(meter.Height!=Paint.Px(40,f))throw new Exception("hover height");
                    if(f==1.25f) {
                        meter.Save("Hover.png");
                        using(var strip=new Bitmap(384,60))
                        using(var g=Graphics.FromImage(strip)){
                            g.Clear(Color.FromArgb(34,31,56));
                            int x=5;
                            foreach(int? val in new int?[]{8,14,30,100,null}){
                                using(var tile=Paint.Meter(f,val,false,val==14)){
                                    g.DrawImageUnscaled(tile,x,5);x+=tile.Width+3;
                                }
                            }
                            strip.Save("Strip.png");
                        }
                    }
                }
            }
        }
        Console.WriteLine("Flyout, spinner start/rotation/hide/resume/stop at 100%, 125%, 150%, 200%.");
        Exception failure=null;
        using(var host=new Control()){
            host.CreateControl();
            host.BeginInvoke(new Action(delegate{
                try { Controller.TestRefresh(Array.IndexOf(args,"--live")>=0);Controller.TestSwitch();Controller.TestStress(); }
                catch(Exception ex){ failure=ex; }
                finally { Application.ExitThread(); }
            }));
            Application.Run();
        }
        if(failure!=null)throw new InvalidOperationException(failure.ToString());
    }
    static void CheckRim(Flyout fly,Rectangle anchor,Bar.Slot slot){
        foreach(bool light in new[]{true,false}){
            fly.LayoutAt(anchor,slot,light);
            using(var bitmap=new Bitmap(fly.Width,fly.Height)){
                fly.DrawToBitmap(bitmap,fly.ClientRectangle);
                int w=bitmap.Width,h=bitmap.Height;
                var expected=light?Color.FromArgb(236,238,240):Color.FromArgb(32,36,41);
                foreach(var pos in new[]{new Point(0,h/2),new Point(w-1,h/2),new Point(w/2,0),new Point(w/2,h-1)}){
                    var p=bitmap.GetPixel(pos.X,pos.Y);
                    if(Math.Abs(p.R-expected.R)>1 || Math.Abs(p.G-expected.G)>1 || Math.Abs(p.B-expected.B)>1)
                        throw new Exception("Rim at "+pos+" was "+p);
                    int x=Math.Max(1,Math.Min(w-2,pos.X)),y=Math.Max(1,Math.Min(h-2,pos.Y));
                    if(bitmap.GetPixel(x,y).ToArgb()!=fly.BackColor.ToArgb())throw new Exception("Rim wider than 1px");
                }
            }
        }
    }
    static void TestPlus(Flyout fly,float scale,Rectangle anchor,Bar.Slot slot){
        var date=new DateTimeOffset(2026,12,16,11,6,0,TimeSpan.FromHours(3));
        var input=new {rateLimits=new {limitId="codex",planType="plus",
            primary=new {windowDurationMins=300,usedPercent=92,resetsAt=date.AddHours(3).AddMinutes(14).ToUnixTimeSeconds()},
            secondary=new {windowDurationMins=10080,usedPercent=32,resetsAt=date.AddDays(6).AddHours(-8).AddMinutes(21).ToUnixTimeSeconds()}},
            accountId="test-only",rateLimitResetCredits=new {availableCount=1,credits=(object)null}};
        var json=new JavaScriptSerializer();
        var s=Snapshot.Parse(json.DeserializeObject(json.Serialize(input)),date);
        if(!s.Both || s.FiveHour.Remaining!=8 || s.Weekly.Remaining!=68)throw new Exception("Plus fields");
        fly.Data=s;fly.Expanded=true;fly.Updated=date;fly.LayoutAt(anchor,slot,false);
        if(!fly.ResetButton.Enabled || fly.RefreshButton.Bottom>=fly.ResetButton.Top ||
           fly.RefreshButton.Width!=fly.ResetButton.Width || fly.RefreshButton.Left!=fly.ResetButton.Left)throw new Exception("Plus layout");
        using(var tile=Paint.Meter(scale,s.Weekly.Remaining,false,true,s.FiveHour.Remaining))
        using(var baseline=Paint.Meter(scale,68,false,true)){
            if(tile.Width<=baseline.Width || tile.Height!=baseline.Height)throw new Exception("Dual tray size");
            CheckBaseline(scale);
            if(scale==1.5f){
                int margin=Paint.Px(8,scale),barHeight=Paint.Px(48,scale);
                int w=fly.Width+margin*2,barY=fly.Height+2*margin;
                using(var screenshot=new Bitmap(w,barY+barHeight))
                using(var g=Graphics.FromImage(screenshot)){
                    g.Clear(Color.FromArgb(25,25,25));
                    using(var menu=new Bitmap(fly.Width,fly.Height)){
                        fly.DrawToBitmap(menu,new Rectangle(0,0,fly.Width,fly.Height));
                        g.TranslateTransform(margin,margin);g.SetClip(fly.Region,System.Drawing.Drawing2D.CombineMode.Replace);
                        g.DrawImageUnscaled(menu,Point.Empty);g.ResetClip();g.ResetTransform();
                    }
                    using(var brush=new SolidBrush(Color.FromArgb(34,33,45)))g.FillRectangle(brush,0,barY,w,barHeight);
                    using(var line=new Pen(Color.FromArgb(71,70,78)))g.DrawLine(line,0,barY,w,barY);
                    g.DrawImageUnscaled(tile,(w-tile.Width)/2,barY+(barHeight-tile.Height)/2);
                    screenshot.Save("CodexWeek-Plus.png",System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        if(scale==1.25f)Capture(fly,"Plus125");
        fly.Expanded=false;fly.LayoutAt(anchor,slot,false);
        if(fly.ResetButton.Visible || !fly.RefreshButton.Visible)throw new Exception("Plus compact");
        if(scale==1.25f)Capture(fly,"PlusCompact");
        fly.Expanded=true;fly.Confirming=true;fly.LayoutAt(anchor,slot,false);
        if(scale==1.25f)Capture(fly,"PlusConfirm");
        fly.Confirming=false;
    }
    static void TestSettings(Flyout fly,float scale,Rectangle anchor,Bar.Slot slot){
        int saves=0;
        Action<bool> update=delegate(bool save){if(save)saves++;fly.LayoutAt(anchor,slot,false);};
        fly.SettingsChanged+=update;
        fly.Data.Balance="47,5";fly.LayoutAt(anchor,slot,false);
        if(fly.Balance!=null || fly.Settings.Width!=fly.Settings.Height || !fly.Settings.Visible)
            throw new Exception("gear/defaults");
        int original=fly.RefreshButton.Height;
        fly.Settings.PerformClick();
        if(!fly.Configuring || fly.RefreshButton.Visible || fly.ResetButton.Visible || !fly.Done.Visible)
            throw new Exception("settings navigation");
        if(scale==1.5f)Capture(fly,"Settings");
        if(fly.Choices.Length!=4 || original!=Paint.Px(32,scale))throw new Exception("button layout");
        for(int i=1;i<4;i++)fly.Choices[i].PerformClick();
        if(!fly.Options.Activity||fly.Choices[3].SwitchState!=true)throw new Exception("activity toggle");
        fly.Choices[3].PerformClick();
        fly.Done.PerformClick();
        if(fly.Configuring || fly.RefreshButton.Height!=original || saves!=4 || fly.Week!=null || fly.Hours==null ||
            fly.Balance!="47,5" || !fly.ResetButton.Enabled || fly.Options.Activity)throw new Exception("settings state");
        if(scale==1.5f)Capture(fly,"CompactCredits");
        for(int mask=0;mask<64;mask++){
            fly.Options=Appearance.Decode(mask);
            fly.LayoutAt(anchor,slot,(mask&1)==1);
            if(fly.Options.Mask!=(mask&~24))throw new Exception("preference round trip");
            foreach(Control child in fly.Controls)if(child.Visible){
                if(!fly.ClientRectangle.Contains(child.Bounds))throw new Exception("clipped "+mask+" "+child.Text+" "+child.Bounds+" in "+fly.ClientRectangle);
                foreach(Control other in fly.Controls)if(other.Visible && child!=other && child.Bounds.IntersectsWith(other.Bounds))
                    throw new Exception("overlap");
            }
            using(var bitmap=Paint.Meter(scale,fly.Week==null?(int?)null:68,false,false,fly.Hours==null?(int?)null:8,fly.Balance))
            using(var icon=Paint.Meter(scale,null,false,false))
                if((bitmap.Width==icon.Width)!=((mask&7)==0))throw new Exception("empty indicator");
        }
        using(var large=Paint.Meter(scale,100,false,false,100,"99999999999999,99")){}
        fly.Options=Appearance.Decode(47);
        fly.LayoutAt(anchor,slot,false);
        var book=new UsageBook();
        var today=DateTime.Today;
        fly.Data.FiveHour=new Limit(8,new DateTimeOffset(today.AddHours(14).AddMinutes(20)),fly.Updated);
        fly.Data.Weekly=new Limit(68,new DateTimeOffset(today.AddDays(2).AddHours(3).AddMinutes(27)),fly.Updated);
        for(int i=0;i<106;i++){
            if(i!=0 && (i*73)%11<3)continue;
            var d=today.AddDays(-i);
            book.Days[d]=137200+(i*7223987L)%34440100;
            var n=i==0?DateTime.Now.Hour:11;
            var hour=book.Hour(d.AddHours(n));
            hour.Local=book.Days[d];hour.Calls=24;hour.Millis=2033486;
            hour.Week=(i+3)%6;hour.Five=7+i%21;
            if(n>0){
                var earlier=book.Hour(d.AddHours(n-1));
                earlier.Local=hour.Local/3;hour.Local-=earlier.Local;
                earlier.Millis=2640000;earlier.Calls=11;earlier.Five=5;
            }
            if(i==6||i==13)hour.Mark(d.AddHours(11),false);
        }
        fly.Activity.Data(book,"");
        if(!fly.Activity.Visible || fly.Activity.Bottom>=fly.RefreshButton.Top)throw new Exception("activity layout");
        for(int m=0;m<4;m++){
            var tab=fly.Activity.Tab(m);
            if(fly.Activity.Tab(1).Width>=fly.Activity.Tab(3).Width ||
                fly.Activity.Hit(new Point(tab.Left,tab.Top+1))!=210+m ||
                fly.Activity.Hit(new Point(tab.Right-1,tab.Bottom-1))!=210+m)throw new Exception("tab bounds");
            fly.Activity.ActivateItem(210+m);
            int n0=m==1?7:0;
            var cell=fly.Activity.Box(n0);
            int columns=new[]{12,7,13,12}[m];
            var across=fly.Activity.Box(n0+(m==1?7:1));var down=fly.Activity.Box(n0+(m==1?1:columns));
            if(across.Left-cell.Right!=4 || (m!=3 && down.Top-cell.Bottom!=4) || cell.Width!=12)
                throw new Exception("inconsistent gutters");
            if(cell.Width!=cell.Height || fly.Activity.Bottom>=fly.RefreshButton.Top)throw new Exception("grid geometry");
            Capture(fly,"Activity"+m+"-"+(int)(100*scale));
            fly.LayoutAt(anchor,slot,true);
            using(var image=new Bitmap(fly.Activity.Width,fly.Activity.Height)){
                fly.Activity.DrawToBitmap(image,fly.Activity.ClientRectangle);
                float factor=image.Width/(float)ActivityView.CardWidth;
                int previous=256;
                for(int level=0;level<5;level++){
                    var c=image.GetPixel((int)((112+level*16)*factor),(int)((fly.Activity.Foot-18)*factor));
                    if(c.ToArgb()!=WidgetStyle.LightActivity[level].ToArgb() || c.G>=previous ||
                        (level>0 && (c.G<=c.R || c.G<=c.B)))throw new Exception("Light activity palette "+level+" "+c);
                    previous=c.G;
                }
            }
            if(scale==1.5f)Capture(fly,"LightActivity"+m);
            fly.LayoutAt(anchor,slot,false);
            if(m==1 && scale==1.5f){
                var r=fly.Activity.Box((today-new DateTime(today.Year,today.Month,1).AddMonths(-2)).Days-6);
                var pt=new Point((int)((r.Left+6)*scale),(int)((r.Top+6)*scale));
                var move=typeof(ActivityView).GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                move.Invoke(fly.Activity,new object[]{new MouseEventArgs(MouseButtons.None,0,pt.X,pt.Y,0)});
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while(wait.ElapsedMilliseconds<500){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                Capture(fly,"Hint");
            }
        }
        var view=fly.Activity;
        var measured=new Usage{Five=0};
        if(!view.ShowFive(measured)||view.ShowFive(new Usage()))throw new Exception("missing or zero five-hour samples");
        fly.Options.Hours=false;fly.LayoutAt(anchor,slot,false);
        if(view.ShowFive(measured)||view.SummaryHeight!=112)throw new Exception("hidden five-hour row");
        fly.Options.Hours=true;
        var saved=fly.Data.FiveHour;fly.Data.FiveHour=null;fly.LayoutAt(anchor,slot,false);
        if(view.ShowFive(measured)||view.SummaryHeight!=112)throw new Exception("weekly only");
        if(scale==1.25f)Capture(fly,"WeeklyOnly");
        fly.Data.FiveHour=saved;fly.LayoutAt(anchor,slot,false);
        view.SelectMode(1);
        view.ActivateItem(207);
        if(scale==1.5f)Capture(fly,"Periods");
        view.ActivateItem(206);
        view.Choose(0);
        view.ActivateItem(203);
        view.Choose(10);
        DateTime a,b;
        view.Range(false,out a,out b);
        var start=new DateTime(today.Year,today.Month,1).AddMonths(-2);
        if(a!=start.AddMonths(-3).AddDays(10)||b!=start.AddDays(1))throw new Exception("backward range");
        view.ActivateItem(205);view.ActivateItem(207);view.ActivateItem(202);
        view.Choose((today-start).Days);view.Range(false,out a,out b);
        if(a!=start || b!=today.AddDays(1))throw new Exception("cumulative range");
        if(scale==1.5f)Capture(fly,"Cumulative");
        view.ActivateItem(207);view.ActivateItem(208);
        view.SelectMode(0);
        view.Range(false,out a,out b);
        if(a.Date!=today || b!=a.AddHours(1))throw new Exception("current hour");
        view.SelectMode(1);
        fly.SettingsChanged-=update;
        fly.Options=new Appearance();
        if(Appearance.Decode(99).Mask!=3)throw new Exception("invalid preference");
        Console.WriteLine("16 option combinations and 48 legacy settings at {0}%",scale*100);
    }
    static void CheckBaseline(float scale){
        using(var tile=Paint.Meter(scale,68,false,false,8)){
            int left=-1,slash=-1,right=-1;
            int start=Paint.Px(8,scale)+Paint.Px(16,scale)+Paint.Px(4,scale);
            for(int y=0;y<tile.Height;y++)for(int x=start;x<tile.Width;x++){
                Color ink=tile.GetPixel(x,y);
                if(ink.A<64)continue;
                if(ink.R>ink.G+40)left=y;
                else if(ink.R<224)slash=y;
                else right=y;
            }
            if(left<0 || slash!=left || slash!=right)
                throw new Exception("Baseline "+scale+" "+left+"/"+slash+"/"+right);
            Console.WriteLine("At {0}% bottom pixels: {1} / {2} / {3}",scale*100,left,slash,right);
        }
    }
    static void Capture(Form f,string name){
        using(var b=new Bitmap(f.Width,f.Height)){
            f.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
            b.Save(name+".png");
        }
    }
}
