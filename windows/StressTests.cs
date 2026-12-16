using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace CodexWeek {
    sealed partial class Controller {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr handle,int flag);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
        static Form NewTaskbar(int n){
            var f=new Form{FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,
                StartPosition=FormStartPosition.Manual,Opacity=0,Bounds=new Rectangle(-25000,-25000,1800+n,60)};
            f.Show();
            return f;
        }
        static Bar.Slot SlotFor(Form f){
            return new Bar.Slot{Taskbar=Bar.Bounds(f.Handle),Edge=Bar.Bounds(f.Handle).Right-340,Scale=1.25f,Hwnd=f.Handle};
        }
        static void SendToSelf(Layer m,int msg){
            SendMessage(m.Handle,msg,IntPtr.Zero,IntPtr.Zero);
        }
        static void Flush(){
            Application.DoEvents();GC.Collect();GC.WaitForPendingFinalizers();Application.DoEvents();
        }
        static void StressDrawing(){
            using(var host=NewTaskbar(0))
            using(var m=new Layer())
            using(var proc=Process.GetCurrentProcess()){
                var b=SlotFor(host);
                var scales=new[]{1f,1.25f,1.5f,1.75f,2f};
                int handles=0,users=0;
                for(int i=-100;i<2500;++i){
                    int n=i+100;
                    b.Scale=scales[n%5];
                    b.Edge=b.Taskbar.Right-200-(n%5)*35;
                    int? v=n%102==101?(int?)null:n%102;
                    m.Display(b,v,(n/5)%2==0,n%3==0);
                    if(i%25==0)Application.DoEvents();
                    AssertFrame(m.AttachedTo(b.Hwnd) && m.Visible && m.Right==b.Edge,"drawing or docking");
                    AssertFrame(m.Bounds.Height==Paint.Px(40,b.Scale),"DPI");
                    if(i==0){Flush(); handles=GetGuiResources(proc.Handle,0);users=GetGuiResources(proc.Handle,1);}
                }
                Flush();
                int gdiDelta=GetGuiResources(proc.Handle,0)-handles;
                int userDelta=GetGuiResources(proc.Handle,1)-users;
                Console.WriteLine("2500 redraws at five scales, GDI delta {0}, USER delta {1}",gdiDelta,userDelta);
                AssertFrame(gdiDelta<5 && userDelta<5,"GDI/USER growth");
                int clicks=0;
                m.Clicked+=delegate{clicks++;};
                for(int i=0;i<100;i++){
                    SendToSelf(m,0x201);SendToSelf(m,0x202);
                    SendToSelf(m,0x204);SendToSelf(m,0x205);
                    SendToSelf(m,0x201);SendToSelf(m,0x2a3);SendToSelf(m,0x202);
                }
                Console.WriteLine("100 left, 100 right and 100 cancelled clicks, actions {0}",clicks);
                AssertFrame(clicks==200,"click count");
            }
        }
        static void StressRecreate(){
            Bar.Slot current=null;
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var app=new Controller(signal,delegate{return new Snapshot();},delegate{return current;})){
                app.timer.Stop();app.panel.Opacity=0;
                app.Tick();app.WaitForRead();
                AssertFrame(!app.meter.Visible,"no bar yet");
                for(int i=0;i<25;i++){
                    using(var host=NewTaskbar(i)){
                        current=SlotFor(host);
                        app.checkBar=app.Now;app.Tick();
                        AssertFrame(app.meter.AttachedTo(current.Hwnd) && app.meter.Visible,"new taskbar "+i);
                        host.Hide();current=null;
                        app.absentSince=app.Now.AddSeconds(-1);
                        app.checkBar=app.Now;app.Tick();
                        host.Show();current=SlotFor(host);
                        app.checkBar=app.Now;app.Tick();
                        AssertFrame(app.meter.AttachedTo(current.Hwnd) && app.meter.Visible,"return after hiding "+i);
                    }
                    Application.DoEvents();
                    current=null;app.absentSince=app.Now.AddSeconds(-1);
                    app.checkBar=app.Now;app.Tick();
                    AssertFrame(!app.meter.Visible,"orphan after teardown");
                }
                Console.WriteLine("25 taskbar hide/show and host destruction/recreation cycles passed.");
            }
        }
        static void CloseMenu(){
            using(var host=NewTaskbar(0))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var app=new Controller(signal,delegate{return new Snapshot();},delegate{return SlotFor(host);})){
                app.timer.Stop();app.panel.Opacity=0;
                app.Tick();app.WaitForRead();
                for(int i=0;i<30;i++){
                    app.panel.Expanded=true;app.ShowPanel();
                    AssertFrame(app.panel.Visible,"could not open the menu");
                    app.panel.Close();
                    Application.DoEvents();
                    AssertFrame(!app.panel.IsDisposed && !app.panel.Visible && !app.panel.Expanded,"closing the menu destroyed it");
                }
                Console.WriteLine("Menu closed and reopened 30 times.");
            }
        }
        static Snapshot Sample(string id,int value){
            var t=DateTimeOffset.UtcNow;
            return new Snapshot{Weekly=new Limit(value,t.AddDays(1),t),Account=id,Available=1,CreditId="only-test-"+id,Expires=t.AddDays(3)};
        }
        static void StressWorkflow(){
            int calls=0,writes=0;
            bool offline=false;
            Snapshot result=Sample("A",8);
            using(var host=NewTaskbar(0))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var app=new Controller(signal,delegate{
                    Interlocked.Increment(ref calls);Thread.Sleep(30);
                    if(offline)throw new TimeoutException();
                    return result;
                },delegate{return SlotFor(host);},delegate(ResetAttempt attempt){
                    Interlocked.Increment(ref writes);
                    result=Sample("B",98);result.Available=0;return Outcome.Reset;
                })){
                app.timer.Stop();app.panel.Opacity=0;app.Tick();app.WaitForRead();
                var f=app.panel;
                app.shown=true;f.Expanded=true;app.ShowPanel();app.Render();
                for(int i=0;i<100;i++)app.Read(false);
                app.WaitForRead();
                AssertFrame(calls==2 && !f.Busy,"duplicate request");
                f.ResetButton.PerformClick();app.Dismiss();app.WaitForRead();
                AssertFrame(!f.Confirming && !f.Visible && writes==0,"dismiss while preparing");
                f.Expanded=true;app.ShowPanel();app.Render();
                result=Sample("B",7);
                f.ResetButton.PerformClick();app.WaitForRead();
                AssertFrame(!f.Confirming && writes==0 && f.Data.Account=="B","account switch");
                f.ResetButton.PerformClick();app.WaitForRead();
                AssertFrame(f.Confirming,"confirm not shown");
                f.BackButton.PerformClick();
                AssertFrame(!f.Confirming && writes==0,"cancel");
                f.ResetButton.PerformClick();app.WaitForRead();
                f.Data.Expires=app.Now.AddSeconds(-1);
                result=Sample("B",7);
                f.AcceptChoice.PerformClick();app.WaitForRead();
                AssertFrame(writes==0 && !f.Confirming,"expired credit");
                f.ResetButton.PerformClick();app.WaitForRead();
                f.Data.Weekly=new Limit(7,app.Now.AddMinutes(-1),app.Now.AddMinutes(-5));
                result=Sample("B",6);app.Tick();app.WaitForRead();
                AssertFrame(writes==0 && !f.Confirming && f.Data.Weekly.Remaining==6,"week switched");
                f.ResetButton.PerformClick();app.WaitForRead();
                AssertFrame(f.Confirming && f.AcceptChoice.Visible,"confirm hidden");
                for(int i=0;i<10;i++)f.AcceptChoice.PerformClick();
                app.WaitForRead();
                AssertFrame(writes==1 && f.Data.Weekly.Remaining==98 && !f.ResetButton.Enabled,"duplicates or assumed reset");
                offline=true;app.Read(false);app.WaitForRead();
                AssertFrame(f.Data.Weekly.Remaining==98 && !f.ResetButton.Enabled,"offline");
                f.Data.Weekly=new Limit(98,app.Now.AddHours(1),app.Now.AddMinutes(-16));
                app.Tick();app.WaitForRead();
                AssertFrame(f.Data==null && f.Error.Length>0,"stale quota");
                offline=false;result=Sample("B",89);
                app.lastTick=app.Now.AddHours(1);app.Tick();app.WaitForRead();
                AssertFrame(f.Data!=null && f.Data.Weekly.Remaining==89 && f.Error.Length==0,"clock correction and reconnect");
                Console.WriteLine("Workflow: 100 simultaneous refresh requests merged, switch/cancel/expiry/offline/reconnect passed, 10 confirmations caused one mock write.");
            }
        }
        static void TestDual(){
            using(var host=NewTaskbar(0)){
                var bar=SlotFor(host);
                var n=DateTimeOffset.UtcNow;
                var sample=new Snapshot{Weekly=new Limit(68,n.AddDays(1),n),FiveHour=new Limit(8,n.AddHours(1),n)};
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
                using(var app=new Controller(signal,delegate{return sample;},delegate{return bar;})){
                    app.timer.Stop();app.panel.Opacity=0;app.Tick();app.WaitForRead();
                    var m=app.meter;var hwnd=m.Handle;
                    AssertFrame(m.AttachedTo(host.Handle) && !m.Display(bar,68,app.light,false,8),"dual first render");
                    AssertFrame(m.Display(bar,68,app.light,false,7),"five-hour change lost");
                    AssertFrame(m.Display(bar,67,app.light,false,7),"weekly change lost");
                    for(int i=0;i<250;i++){
                        m.Display(bar,i%101,false,i%2==0,i%5==0?(int?)null:100-(i%101));
                        AssertFrame(m.Visible && m.Handle==hwnd && m.Right==bar.Edge,"changing pair re-created the layer");
                    }
                    sample.FiveHour=new Limit(8,n.AddSeconds(-1),n);
                    sample=new Snapshot{Weekly=sample.Weekly,FiveHour=new Limit(100,n.AddHours(5),n)};
                    app.Tick();app.WaitForRead();
                    AssertFrame(app.panel.Data.Weekly.Remaining==68 && app.panel.Data.FiveHour.Remaining==100,"refresh 5h only");
                    AssertFrame(!m.Display(bar,68,app.light,false,100),"missing updated 5h frame");
                    Console.WriteLine("Plus: 250 dual/single transitions, 5h renewal preserved weekly balance.");
                }
            }
        }
        internal static void TestStress(){
            var issues=new List<string>();
            foreach(var check in new Action[]{StressDrawing,StressRecreate,CloseMenu,StressWorkflow,TestDual}){
                try{check();}catch(Exception ex){issues.Add(check.Method.Name+" "+ex.Message);}
            }
            if(issues.Count>0)throw new Exception(string.Join(" | ",issues));
        }
    }
}
