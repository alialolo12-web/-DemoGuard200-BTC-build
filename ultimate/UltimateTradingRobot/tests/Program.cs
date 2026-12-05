using System;
using cAlgo.Robots;
class Tests
{
    static int n;
    static void Check(bool b,string name){n++;if(!b)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
    static void Main()
    {
        var t=new DateTime(2026,12,7,10,0,0,DateTimeKind.Utc);
        ShadowTrack New(bool trailing=false)=>new ShadowTrack("TEST",false,trailing,250,.25,.60,.0001,_=>{});
        var a=New();Check(a.Submit(t,1,10),"submit");
        a.Tick(new Quote(t.AddMilliseconds(249),1.1,1.10002));Check(a.Busy&&a.Closed==0,"no pre-latency close");
        a.Tick(new Quote(t.AddMilliseconds(250),1.1,1.10002));
        a.Tick(new Quote(t.AddMilliseconds(500),1.102,1.10202));
        Check(a.Closed==0,"exit delay");
        a.Tick(new Quote(t.AddMilliseconds(750),1.102,1.10202));Check(a.Closed==1&&Math.Abs(a.NetPips-14.15)<1e-8,"target capped and costs");
        var b=New();b.Submit(t,1,10);b.Tick(new Quote(t.AddMilliseconds(250),1.1,1.10002));
        b.Tick(new Quote(t.AddMilliseconds(500),1.098,1.09802));b.Tick(new Quote(t.AddMilliseconds(750),1.097,1.09702));
        Check(b.Closed==1&&b.NetPips< -30,"adverse gap can exceed planned stop");
        var c=New();c.Submit(t,1,10);c.Tick(new Quote(t.AddMilliseconds(250),1.1,1.1005));Check(!c.Busy&&c.Closed==0,"wide spread");
        c=New();c.Submit(t,1,10);c.Tick(new Quote(t.AddSeconds(31),1.1,1.10002));Check(!c.Busy,"stale quote");
        Check(!New().Submit(t.AddHours(10),1,10),"outside entry session");
        Check(!New().Submit(t.AddDays(5),1,10),"weekend");
        Check(ShadowTrack.TrailFloor(10,7,-10,.25,.6)==-10,"trailing threshold");
        Check(Math.Abs(ShadowTrack.TrailFloor(10,8,-10,.25,.6)-.85)<1e-8,"cost breakeven");
        Check(Math.Abs(ShadowTrack.TrailFloor(10,15,.85,.25,.6)-7)<1e-8,"trail profit");
        Check(ShadowTrack.TrailFloor(10,3,7,.25,.6)==7,"no loosen");
        var d=New();d.Submit(t,-1,10);d.Tick(new Quote(t.AddMilliseconds(250),1.1,1.10002));
        d.Tick(new Quote(t.AddMilliseconds(500),1.098,1.09802));d.Tick(new Quote(t.AddMilliseconds(750),1.098,1.09802));
        Check(d.Closed==1&&Math.Abs(d.NetPips-14.15)<1e-8,"sell target and costs");
        var e=New(true);e.Submit(t,1,10);e.Tick(new Quote(t.AddMilliseconds(250),1.1,1.10002));
        e.Tick(new Quote(t.AddMilliseconds(500),1.101,1.10102));e.Tick(new Quote(t.AddMilliseconds(750),1.1002,1.10022));
        e.Tick(new Quote(t.AddMilliseconds(1000),1.1,1.10002));e.Tick(new Quote(t.AddMilliseconds(1250),1.1,1.10002));
        Check(e.Closed==1&&e.NetPips<0,"trailing not guaranteed against gap");
        Check(a.Report().Contains("INSUFFICIENT"),"no promotion on one win");
        Console.WriteLine("ALL "+n+" deterministic cases passed. Not live fills or profitability.");
    }
}
