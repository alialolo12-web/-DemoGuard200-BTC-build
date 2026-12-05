using System;
using System.Globalization;
using System.Collections.Generic;
namespace cAlgo.Robots
{
    // Compact reviewed UTC windows. This format validates shape and freshness, not source authenticity.
    public static class ReviewedCalendarPayload
    {
        private static bool Time(string s,out DateTime t)
        {
            t=DateTime.MinValue;
            if(s.Length!=12)return false;
            foreach(char c in s)if(c<'0'||c>'9')return false;
            return DateTime.TryParseExact(s,"yyyyMMddHHmm",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out t);
        }
        public static CalendarGate Invalid()=>new CalendarGate(DateTime.MinValue,DateTime.MinValue,DateTime.MinValue,Array.Empty<NewsWindow>());
        public static bool TryParse(string payload,out CalendarGate calendar)
        {
            calendar=Invalid();
            if(string.IsNullOrEmpty(payload)||payload.Length>5500)return false;
            var fields=payload.Split('|');
            if(fields.Length<5||fields.Length>204||fields[0]!="UTRCAL1")return false;
            DateTime review,start,end;
            if(!Time(fields[1],out review)||!Time(fields[2],out start)||!Time(fields[3],out end))return false;
            var windows=new List<NewsWindow>();
            DateTime last=DateTime.MinValue;
            for(int i=4;i<fields.Length;i++)
            {
                var p=fields[i].Split(',');
                if(p.Length!=2||!Time(p[0],out var a)||!Time(p[1],out var b)||a<start||b>end||a>=b||a<=last)return false;
                windows.Add(new NewsWindow(a,b,"reviewed scheduled-event blackout"));
                last=b;
            }
            var result=new CalendarGate(review,start,end,windows);
            if(!result.Valid)return false;
            calendar=result;return true;
        }
        public static bool Blocked(CalendarGate active,CalendarGate compiled,DateTime utc,int lookahead,out string reason)
        {
            reason="missing calendar";
            if(active==null||compiled==null||!compiled.Valid)return true;
            if(active.Blocked(utc,lookahead,out reason))return true;
            return compiled.KnownWindowBlocked(utc,lookahead,out reason);
        }
    }
}
