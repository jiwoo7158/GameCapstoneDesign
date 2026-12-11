using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

public static class RawProfileExport
{
    sealed class Stat { public long count; public double total, self; }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Cell(string s) => "\""+s.Replace("\"","\"\"")+"\"";

    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Editor Play before exporting.");
        string input = EditorUtility.OpenFilePanel("Select captured Policy OFF RAW", Path.Combine(Application.persistentDataPath,"FragmentProfiles"), "raw");
        if (string.IsNullOrEmpty(input)) return;
        string output = Path.Combine(Path.GetDirectoryName(input), Path.GetFileNameWithoutExtension(input) + "_analysis_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff"));
        Export(input, output);
    }

    public static void RunFolder()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Editor Play before exporting.");
        string folder = EditorUtility.OpenFolderPanel("Select capture result folder", Path.Combine(Application.persistentDataPath,"FragmentProfiles"), "");
        if (string.IsNullOrEmpty(folder)) return;
        string[] inputs = Directory.GetFiles(folder, "PolicyOff_*.raw", SearchOption.TopDirectoryOnly);
        Array.Sort(inputs, StringComparer.Ordinal);
        if (inputs.Length == 0) throw new InvalidOperationException("No PolicyOff_*.raw captures in the selected folder.");
        string outputRoot = Path.Combine(folder, "analysis_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff"));
        foreach (string input in inputs) Export(input, Path.Combine(outputRoot, Path.GetFileNameWithoutExtension(input)));
        Debug.Log("[PolicyOffAnalysis] Folder export complete: " + outputRoot);
    }
    private static void Export(string input, string output)
    {
        Directory.CreateDirectory(output);
        try
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Editor Play before exporting.");
            Directory.CreateDirectory(output);
            ProfilerDriver.enabled=false;
            if(!ProfilerDriver.LoadProfile(input,false)) throw new Exception("LoadProfile failed");
            int first=ProfilerDriver.firstFrameIndex,last=ProfilerDriver.lastFrameIndex;
            int margin=(last-first+1)/20;
            var stats=new Dictionary<string,Stat>();
            var threadFrames=new Dictionary<string,int>();
            var frames=new StringBuilder("frame,thread,frame_ms,selected_middle90\n");
            for(int f=first;f<=last;f++)
            {
            if((f-first)%32==0) EditorUtility.DisplayProgressBar("Policy OFF capture analysis", "Reading CPU main/render thread samples", (float)(f-first)/Math.Max(1,last-first));
            for(int t=0;t<256;t++)
            using(var data=ProfilerDriver.GetRawFrameDataView(f,t))
            {
                if(!data.valid)break;
                string thread=data.threadName;
                if(thread!="Main Thread" && thread!="Render Thread")continue;
                bool selected=f>=first+margin && f<=last-margin;
                frames.Append(f).Append(',').Append(Cell(thread)).Append(',').Append(data.frameTimeMs.ToString("R",Inv)).Append(',').Append(selected).AppendLine();
                if(!selected)continue;
                if(!threadFrames.ContainsKey(thread))threadFrames[thread]=0;
                threadFrames[thread]++;
                for(int i=0;i<data.sampleCount;i++)
                {
                    string key=thread+"\t"+data.GetSampleName(i);
                    if(!stats.TryGetValue(key,out var stat))stats[key]=stat=new Stat();
                    double total=data.GetSampleTimeMs(i),children=0;
                    int next=i+1;
                    for(int c=0;c<data.GetSampleChildrenCount(i) && next<data.sampleCount;c++)
                    { children+=data.GetSampleTimeMs(next);next+=1+data.GetSampleChildrenCountRecursive(next); }
                    stat.count++;stat.total+=total;stat.self+=Math.Max(0,total-children);
                }
            }
            }
            var csv=new StringBuilder("thread,marker,calls,frames,total_ms,self_ms,mean_ms_per_frame,self_ms_per_frame\n");
            foreach(var pair in stats)
            {
                string[] key=pair.Key.Split('\t');var v=pair.Value;int n=threadFrames[key[0]];
                csv.Append(Cell(key[0])).Append(',').Append(Cell(key[1])).Append(',').Append(v.count).Append(',').Append(n).Append(',').Append(v.total.ToString("R",Inv)).Append(',').Append(v.self.ToString("R",Inv)).Append(',').Append((v.total/n).ToString("R",Inv)).Append(',').Append((v.self/n).ToString("R",Inv)).AppendLine();
            }
            File.WriteAllText(Path.Combine(output,"frames.csv"),frames.ToString());
            File.WriteAllText(Path.Combine(output,"markers-middle90.csv"),csv.ToString());
            File.WriteAllText(Path.Combine(output,"DONE.txt"),$"Input={input}; First={first}; Last={last}; TrimEachEnd={margin}; Main/render inclusive markers overlap. Self time excludes direct child durations. GPU not exported. Trim applies only to loaded frames; Profiler retention may omit earlier frames from the original capture.");
            Debug.Log("[PolicyOffAnalysis] Export complete: " + output);
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(output,"FAILED.txt"),ex.ToString());throw;}
        finally { EditorUtility.ClearProgressBar(); }
    }
}
