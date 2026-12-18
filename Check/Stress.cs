using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SubLens;

static class Stress
{
    public static async Task Test()
    {
        using var reader=new SubtitleReader();
        foreach(var dims in new[]{ (880,42,28),(1300,48,36),(1000,110,32),(630,32,20),(1590,57,39),(2100,82,55),(2930,125,73),(500,28,16),(900,76,26)})
        {
            int w=dims.Item1,h=dims.Item2, font=dims.Item3;
            string line=(h==110||h==76)?"Ahora tenemos que irnos.\nVolveremos mañana.":"¿Dónde está la estación de tren?";
            using var frame=Check.Caption(line,"Arial",font,w,h);
            var elapsed=Stopwatch.StartNew();
            var r=reader.Read(frame,Language.Auto);
            Console.WriteLine($"{w}x{h} at {font}px {(r.Text==line.Replace('\n',' ')?"OK":"CHECK")} [{elapsed.ElapsedMilliseconds}ms {r.Confidence:F3}] {r.Text} {string.Join(";",r.Rows??[])}");
        }
        int i=0;
        List<string> results=[];
        List<string> sent=[];
        using var cts=new CancellationTokenSource();
        var watch=new Watch(async (s,t)=>{
            sent.Add(s);
            await Task.Delay(s=="outdated"?300:5);
            return s.ToUpperInvariant();
        },r=>results.Add(r));
        try
        {
            await watch.Run(()=>{
                i++;
                if(i==36)cts.Cancel();
                var line=i switch{<=2=>"outdated",<=6=>"hello",<=9=>"hello!",<=12=>"",<=18=>"hello",<=20=>"hello",<=22=>"now",_=>"goodbye"};
                return new Reading(line,1,Script.Universal);
            },cts.Token,30);
        }
        catch(OperationCanceledException){}
        Console.WriteLine("Inputs: "+string.Join("/",sent)+" Outputs: "+string.Join("/",results));
        if(results.Contains("OUTDATED") || sent.Count!=4 || !results.Contains("GOODBYE") || !results.Contains("") || !results.Contains("NOW"))
            throw new Exception("Queue check failed.");
        Console.WriteLine("OK  stale result suppressed, repeat cached, blanks cleared, close cancelled");
    }
}

