using System;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace CodexWeek {
    // Built into InterfaceTests.exe only. Own windows are kept off the desktop.
    sealed partial class Controller {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        internal static void TestSwitch(){
            // Use an off-screen test taskbar and two peer windows. No program
            // on the user's actual desktop is activated or sent input.
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var host=new Form())
            using(var peer=new Form()){
                foreach(Form window in new[]{host,peer}){
                    window.FormBorderStyle=FormBorderStyle.None;
                    window.ShowInTaskbar=false;
                    window.StartPosition=FormStartPosition.Manual;
                    window.Bounds=new Rectangle(-25000,-25000,1560,60);
                    window.Opacity=0;
                    window.Show();
                }
                var bounds=Bar.Bounds(host.Handle);
                var task=new Bar.Slot{Taskbar=bounds,Edge=bounds.Right-400,Hwnd=host.Handle,Scale=1.25f};
                var now=DateTimeOffset.UtcNow;
                var good=new Snapshot{Weekly=new Limit(17,now.AddDays(1),now)};
                using(var app=new Controller(signal,delegate{return good;},delegate{return task;})){
                    app.timer.Stop();app.Tick();app.WaitForRead();
                    var m=app.meter;
                    var hwnd=m.Handle;
                    AssertFrame(m.AttachedTo(task.Hwnd),"child attachment");
                    AssertFrame(m.Visible && m.Right==task.Edge && m.Bounds.Top==bounds.Top+5,"initial child position "+m.Bounds+" host "+bounds);
                    int hidden=0;
                    m.VisibleChanged+=delegate{if(!m.Visible)hidden++;};
                    for(int i=0;i<60;i++){
                        SetWindowPos(i%2==0?peer.Handle:host.Handle,IntPtr.Zero,0,0,0,0,0x13);
                        task.Covered=i%3==0;
                        app.absentSince=now.AddSeconds(-1);
                        app.checkBar=now;app.Tick();
                        m.Display(task,i%2==0?9:10,false,i%4==0);
                        Application.DoEvents();
                        AssertFrame(m.Visible && m.Handle==hwnd && m.AttachedTo(host.Handle),"child disappeared");
                        AssertFrame(m.Right==task.Edge && m.Bounds.Top==bounds.Top+5,"after switch "+m.Bounds+" host "+bounds);
                    }
                    AssertFrame(hidden==0,"child hidden");
                    Console.WriteLine("60 taskbar order changes with stable child HWND and coordinates.");
                    task.Hwnd=peer.Handle;
                    task.Covered=false;
                    app.Render();
                    AssertFrame(m.Visible && m.AttachedTo(peer.Handle),"replacement taskbar");
                }
            }
        }
        static void AssertFrame(bool ok,string message){
            if(!ok) throw new Exception("Refresh test: "+message);
        }
        void WaitForRead(){
            var elapsed=Stopwatch.StartNew();
            while(panel.Busy && elapsed.ElapsedMilliseconds<25000){
                Application.DoEvents();Thread.Sleep(6);
            }
            AssertFrame(!panel.Busy,"timed out");
        }
        internal static void TestRefresh(bool live){
            var bar=new Bar.Slot{Taskbar=new Rectangle(-25000,-25000,2560,60),Edge=-23100,Scale=1.25f};
            var current=bar;
            int calls=0;
            var now=DateTimeOffset.UtcNow;
            var good=new Snapshot{Weekly=new Limit(10,now.AddDays(1),now),Available=1,Account="TEST"};
            Func<Snapshot> next=delegate{return good;};
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var app=new Controller(signal,delegate(bool detail){
                Interlocked.Increment(ref calls);
                Thread.Sleep(45);return next();
            },delegate{return current;})){
                app.timer.Stop();app.panel.Opacity=0;
                AssertFrame(SynchronizationContext.Current is WindowsFormsSynchronizationContext,"no UI message loop");
                app.Tick();app.WaitForRead();
                var layer=app.meter;var menu=app.panel;
                var handle=layer.Handle;var rect=layer.Bounds;
                int hidden=0,recreated=0,moved=0,closedMenu=0;
                layer.VisibleChanged+=delegate{if(!layer.Visible)hidden++;};
                layer.HandleDestroyed+=delegate{recreated++;};
                layer.LocationChanged+=delegate{moved++;};
                menu.VisibleChanged+=delegate{if(!menu.Visible){closedMenu++;Console.WriteLine("Flyout visibility changed at request "+calls);}};
                menu.Deactivate+=delegate{Console.WriteLine("Flyout deactivated at request "+calls);};
                AssertFrame(layer.Visible && rect.Right==bar.Edge,"initial surface position");
                AssertFrame(!layer.Display(bar,10,app.light,false),"unchanged initial frame was repainted");
                app.due=now;app.Tick();
                AssertFrame(menu.Busy && !menu.Visible && layer.Bounds==rect,"background refresh start");
                app.WaitForRead();
                AssertFrame(calls==2 && !menu.Visible && layer.Handle==handle,"background refresh end");
                app.shown=true;menu.Expanded=true;app.ShowPanel();app.Render();
                menu.Configure(true);
                menu.Choices[3].PerformClick();
                menu.Configure(false);
                AssertFrame(menu.ShowActivity && menu.Activity.Visible,"activity enabled");
                app.activityOwner="TEST";
                app.activityCache=new ActivityReader();
                menu.Configure(true);
                menu.Choices[3].PerformClick();
                menu.Configure(false);
                AssertFrame(!menu.ShowActivity && app.activityCache==null && app.activityOwner==null,"activity disabled");
                var menuRect=menu.Bounds;
                var menuHandle=menu.Handle;
                for(int i=0;i<5;i++){
                    menu.RefreshButton.PerformClick();
                    AssertFrame(menu.RefreshButton.Spinning,"not spinning while reading");
                    AssertFrame(menu.Busy && menu.Visible && !menu.RefreshButton.Enabled,"refresh started "+i+" busy="+menu.Busy+" visible="+menu.Visible+" button="+menu.RefreshButton.Enabled+" calls="+calls+" expanded="+menu.Expanded+" hidden="+closedMenu);
                    AssertFrame(!layer.Display(bar,10,app.light,true),"extra redraw on click");
                    app.WaitForRead();
                    AssertFrame(!menu.RefreshButton.Spinning && menu.RefreshButton.Angle==0,"spinner after success");
                    AssertFrame(!layer.Display(bar,10,app.light,true),"extra redraw after response");
                    AssertFrame(menu.Visible && menu.Handle==menuHandle && menu.Bounds==menuRect,"popup changed");
                }
                AssertFrame(calls==7 && moved==0,"moving on refresh");
                current=null;app.checkBar=now;app.Tick();
                current=bar;app.checkBar=now;app.Tick();
                AssertFrame(layer.Visible && menu.Visible,"transient missing taskbar");
                next=delegate{throw new TimeoutException();};
                menu.RefreshButton.PerformClick();app.WaitForRead();
                AssertFrame(menu.Data.Weekly==good.Weekly && !menu.ResetButton.Enabled && menu.Error.Length>0,"connection failure");
                AssertFrame(!menu.RefreshButton.Spinning && menu.RefreshButton.Angle==0,"spinner after failure");
                AssertFrame(layer.Bounds==rect && moved==0,"failed read changed position");
                next=delegate{return new Snapshot{Weekly=new Limit(9,now.AddDays(1),now)};};
                menu.RefreshButton.PerformClick();
                AssertFrame(layer.Bounds==rect && menu.Data.Weekly==good.Weekly,"lost previous value");
                app.WaitForRead();
                AssertFrame(menu.Data.Weekly.Remaining==9 && layer.Width<rect.Width && layer.Right==bar.Edge,
                    "changed value "+menu.Data.Weekly.Remaining+" before "+rect+" now "+layer.Bounds+" actual "+Bar.Bounds(layer.Handle)+" edge "+bar.Edge);
                AssertFrame(!layer.Display(bar,9,app.light,true),"new frame was not committed");
                next=delegate{return new Snapshot();};
                menu.RefreshButton.PerformClick();app.WaitForRead();
                AssertFrame(layer.Visible && layer.Width==40 && layer.Right==bar.Edge,"icon-only response");
                if(live){
                    next=delegate{return Api.Read(false);};
                    for(int i=0;i<2;++i){
                        menu.RefreshButton.PerformClick();
                        app.WaitForRead();
                        AssertFrame(menu.Data!=null && menu.Data.Weekly!=null && menu.Error.Length==0,"live lookup");
                        Console.WriteLine("Live read "+(i+1)+" OK, window "+layer.Bounds.Size);
                    }
                }
                AssertFrame(hidden==0 && recreated==0 && closedMenu==0 && layer.Handle==handle,
                    "lost window, hidden="+hidden+" recreated="+recreated+" menu closed="+closedMenu+" same handle="+(layer.Handle==handle));
                Console.WriteLine("Passed "+calls+" reads. Indicator hidden 0 times, recreated 0 times, popup closed 0 times.");
            }
        }
    }
}
