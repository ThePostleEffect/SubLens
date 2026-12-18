using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.LatinV5;
using Sdcb.SimdPaddleOCR.Models.KoreanV5;
using Sdcb.SimdPaddleOCR.Models.EastSlavicV5;
using Sdcb.SimdPaddleOCR.Models.CyrillicV5;
using Sdcb.SimdPaddleOCR.Models.ArabicV5;
using Sdcb.SimdPaddleOCR.Models.GreekV5;
using Sdcb.SimdPaddleOCR.Models.DevanagariV5;
using Sdcb.SimdPaddleOCR.Models.ThaiV5;
using Sdcb.SimdPaddleOCR.Models.TamilV5;
using Sdcb.SimdPaddleOCR.Models.TeluguV5;

namespace SubLens;

internal readonly record struct Reading(string Text, double Confidence, Script Used, Rectangle[]? Rows=null,string[]? RowText=null)
{
    public static Reading Empty => new("", 0, Script.Universal);
}

internal sealed class SubtitleReader : IDisposable
{
    readonly PaddleOcrDetector detector;
    readonly Dictionary<Script,PaddleOcrRecognizer> models = new();
    Script preferred = Script.Universal;
    byte[] buffer = [];
    byte[] crop = [];
    public bool HadDetections {get;private set;}
    static readonly Script[] Alternatives = [Script.Latin, Script.Korean, Script.Slavic, Script.Arabic, Script.Devanagari,
        Script.Thai, Script.Greek, Script.Cyrillic, Script.Tamil, Script.Telugu];

    public SubtitleReader()
    {
        using var graph = ChineseV6SmallModel.Detection.OpenRead();
        detector = new(graph, new() { Backend = OcrBackend.Cpu, LimitSideLength = 1280,
            BoxThreshold = .49f, MaxPooledSessions = 1, MaxSessionCacheEntries = 3 },
            Math.Clamp(Environment.ProcessorCount / 4, 1, 4));
    }

    public void Prepare(Script script)
    {
        preferred = script;
        GetModel(script);
    }

    PaddleOcrRecognizer GetModel(Script script)
    {
        if (models.TryGetValue(script, out var current)) return current;
        (Stream graph, Stream keys) = script switch
        {
            Script.Latin => (LatinV5Model.OpenRead(), LatinV5Model.OpenDictionary()),
            Script.Korean => (KoreanV5Model.OpenRead(), KoreanV5Model.OpenDictionary()),
            Script.Slavic => (EastSlavicV5Model.OpenRead(), EastSlavicV5Model.OpenDictionary()),
            Script.Cyrillic => (CyrillicV5Model.OpenRead(), CyrillicV5Model.OpenDictionary()),
            Script.Arabic => (ArabicV5Model.OpenRead(), ArabicV5Model.OpenDictionary()),
            Script.Greek => (GreekV5Model.OpenRead(), GreekV5Model.OpenDictionary()),
            Script.Devanagari => (DevanagariV5Model.OpenRead(), DevanagariV5Model.OpenDictionary()),
            Script.Thai => (ThaiV5Model.OpenRead(), ThaiV5Model.OpenDictionary()),
            Script.Tamil => (TamilV5Model.OpenRead(), TamilV5Model.OpenDictionary()),
            Script.Telugu => (TeluguV5Model.OpenRead(), TeluguV5Model.OpenDictionary()),
            _ => (ChineseV6SmallModel.Recognition.OpenRead(), ChineseV6SmallModel.Dictionary.OpenRead())
        };
        using (graph) using (keys)
            return models[script] = new PaddleOcrRecognizer(graph, keys, new() { Backend = OcrBackend.Cpu, MaxPooledSessions = 1 });
    }

    // Copy only the selected pixels. No stream of frames or captions is written to disk.
    public Reading Read(Bitmap frame, Language source, Rectangle? anchor=null)
    {
        int width = frame.Width, height = frame.Height;
        var locked = frame.LockBits(new(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        int stride = locked.Stride;
        try
        {
            if (buffer.Length < stride * height) buffer = new byte[stride * height];
            Marshal.Copy(locked.Scan0, buffer, 0, stride * height);
        }
        finally { frame.UnlockBits(locked); }

        var found = detector.Detect(buffer.AsSpan(0, stride * height), width, height, stride);
        HadDetections=found.Boxes.Length!=0;
        List<Rectangle> rows = [];
        foreach (var b in found.Boxes.OrderBy(b => b.Y1 + b.Y3))
        {
            if (b.Height < 7 || b.Width < 5 || b.Height > b.Width * 2.2) continue;
            var box = Rectangle.FromLTRB(Math.Max(0, (int)Math.Min(b.X1,b.X4)), Math.Max(0, (int)Math.Min(b.Y1,b.Y2)),
                Math.Min(width, (int)Math.Ceiling(Math.Max(b.X2,b.X3))), Math.Min(height, (int)Math.Ceiling(Math.Max(b.Y3,b.Y4))));
            if (box.Width < 4 || box.Height < 5) continue;
            // Join fragments on a common baseline, leaving two-line subtitles in reading order.
            var i = rows.FindIndex(r => Math.Abs(r.Top+r.Bottom-box.Top-box.Bottom) < .8 * Math.Max(r.Height, box.Height)
                && Math.Max(r.Left-box.Right,box.Left-r.Right)<Math.Max(r.Height,box.Height)*2.8);
            if (i < 0) rows.Add(box); else rows[i] = Rectangle.Union(rows[i],box);
        }
        if (rows.Count == 0) return Reading.Empty;
        if(anchor.HasValue) rows=ScanBand.Connected(rows,anchor.Value);
        var lines = new List<Reading>();
        List<Rectangle> positions=[];
        foreach (var box in rows.OrderByDescending(r => r.Width * r.Height).Take(3).OrderBy(r => r.Top))
        {
            int pitch = box.Width * 3, len = pitch * box.Height;
            if (crop.Length < len) crop = new byte[len];
            for (int y = 0; y < box.Height; y++)
                Buffer.BlockCopy(buffer, (box.Top + y)*stride + box.Left*3, crop, y*pitch, pitch);

            Reading Run(Script s)
            {
                var r = GetModel(s).Recognize(crop.AsSpan(0,len),box.Width,box.Height,pitch);
                string clean = Regex.Replace(r.Text, @"\s+", " ").Trim();
                return new(clean, r.Score, s);
            }
            var best = Run(source == Language.Auto ? preferred : source.Script);
            if (source == Language.Auto && (best.Confidence < .82 || !IsPlausible(best) || !HasScript(best)))
            {
                if (preferred != Script.Universal)
                {
                    var other = Run(Script.Universal);
                    if (other.Confidence > best.Confidence || !IsPlausible(best) || !HasScript(best)) best = other;
                }
                if (best.Confidence < .82 || !IsPlausible(best))
                {
                    foreach (var s in Alternatives)
                    {
                        if (s == preferred) continue;
                        var other = Run(s);
                        if (IsPlausible(other) && HasScript(other) && (other.Confidence > best.Confidence + .025 || !IsPlausible(best)))
                            best = other;
                        if (best.Confidence > .91 && IsPlausible(best)) break;
                    }
                }
            }
            if (IsPlausible(best) && best.Confidence >= (best.Text.Length <= 2 ? .76 : .62))
            {
                if (best.Confidence >= .84 && source == Language.Auto && HasScript(best)) preferred = best.Used;
                lines.Add(best);
                positions.Add(box);
            }
        }
        if (lines.Count == 0) return Reading.Empty;
        var text = string.Join(" ",lines.Select(l => l.Text));
        return text.Length > 460 ? Reading.Empty : new(text,lines.Average(l => l.Confidence),lines[0].Used,positions.ToArray(),lines.Select(l=>l.Text).ToArray());
    }

    static bool IsPlausible(Reading r) => r.Text.Any(char.IsLetterOrDigit) &&
        (r.Text.Length >= 2 || r.Text[0] >= 0x3000 || r.Text[0] == 'I') &&
        !Regex.IsMatch(r.Text, @"(.)\1{6,}");
    static bool HasScript(Reading r)
    {
        string pattern = r.Used switch
        {
            Script.Korean => @"[\uac00-\ud7af]", Script.Cyrillic or Script.Slavic => @"[\u0400-\u052f]",
            Script.Arabic => @"[\u0600-\u06ff]", Script.Greek => @"[\u0370-\u03ff]", Script.Thai => @"[\u0e00-\u0e7f]",
            Script.Devanagari => @"[\u0900-\u097f]", Script.Tamil => @"[\u0b80-\u0bff]", Script.Telugu => @"[\u0c00-\u0c7f]",
            Script.Latin => @"[a-zA-Z\u00c0-\u024f]", _ => "."
        };
        return Regex.IsMatch(r.Text, pattern);
    }
    internal void ClearPixels()
    {
        Array.Clear(buffer);
        Array.Clear(crop);
    }
    public void Dispose()
    {
        detector.Dispose();
        foreach (var m in models.Values) m.Dispose();
    }
}
