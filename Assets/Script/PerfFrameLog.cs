using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

// Opt-in frame-time recorder for player builds. Does nothing unless the game is started
// with the "-perflog" command-line argument. Records only while a battle is in the Playing
// phase and writes one summary per match next to the executable (perflog.txt).
public sealed class PerfFrameLog : MonoBehaviour
{
    private readonly List<float> frames = new(65536);
    private int maxPlayers;
    private string matchLabel;
    private bool recording;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-perflog") < 0) return;
        var host = new GameObject("PerfFrameLog");
        DontDestroyOnLoad(host);
        host.AddComponent<PerfFrameLog>();
    }

    // "-profilelog" (development builds only): stream Unity Profiler data for each battle to
    // profile_<time>.raw next to the executable, for opening in the Editor Profiler afterwards.
    private bool profileLog;
    private void Awake() => profileLog = Debug.isDebugBuild && Array.IndexOf(Environment.GetCommandLineArgs(), "-profilelog") >= 0;

    private void SetProfilerLogging(bool on)
    {
        if (!profileLog) return;
        if (on)
        {
            string folder = Path.GetDirectoryName(Application.dataPath) ?? Application.persistentDataPath;
            UnityEngine.Profiling.Profiler.logFile = Path.Combine(folder, "profile_" + DateTime.Now.ToString("HHmmss"));
            UnityEngine.Profiling.Profiler.enableBinaryLog = true;
            UnityEngine.Profiling.Profiler.enabled = true;
        }
        else
        {
            UnityEngine.Profiling.Profiler.enabled = false;
            UnityEngine.Profiling.Profiler.enableBinaryLog = false;
            UnityEngine.Profiling.Profiler.logFile = "";
        }
    }

    private void Update()
    {
        BattleManager battle = BattleManager.Instance;
        bool playing = battle != null && battle.Phase == BattleStartPhase.Playing;
        if (playing)
        {
            if (!recording) { recording = true; frames.Clear(); maxPlayers = 0; matchLabel = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); SetProfilerLogging(true); }
            frames.Add(Time.unscaledDeltaTime * 1000f);
            maxPlayers = Mathf.Max(maxPlayers, Player.ActiveCombatants.Count);
        }
        else if (recording && (battle == null || battle.Phase == BattleStartPhase.Ended))
        {
            recording = false;
            SetProfilerLogging(false);
            Write();
        }
    }

    private void OnApplicationQuit()
    {
        if (recording) { SetProfilerLogging(false); Write(); }
    }

    private void Write()
    {
        if (frames.Count < 30) return;
        var sorted = new List<float>(frames);
        sorted.Sort();
        int n = sorted.Count;
        double sum = 0; foreach (float f in frames) sum += f;
        double low1 = 0; int tail = Math.Max(1, n / 100);
        for (int i = n - tail; i < n; i++) low1 += sorted[i];
        low1 /= tail;
        int over33 = 0, over50 = 0, over100 = 0;
        foreach (float f in frames) { if (f > 33.4f) over33++; if (f > 50f) over50++; if (f > 100f) over100++; }
        double mean = sum / n;
        var line = new StringBuilder();
        line.AppendFormat("[{0}] players={1} res={2}x{3} frames={4} seconds={5:F0} | mean={6:F2}ms ({7:F1}fps) median={8:F2}ms p95={9:F2} p99={10:F2} max={11:F1} | 1%low={12:F1}fps | >33ms={13} >50ms={14} >100ms={15}",
            matchLabel, maxPlayers, Screen.width, Screen.height, n, sum / 1000, mean, 1000 / mean, sorted[n / 2],
            sorted[(int)(n * .95)], sorted[(int)(n * .99)], sorted[n - 1], 1000 / low1, over33, over50, over100);
        line.AppendLine();
        try
        {
            string folder = Path.GetDirectoryName(Application.dataPath) ?? Application.persistentDataPath;
            File.AppendAllText(Path.Combine(folder, "perflog.txt"), line.ToString());
        }
        catch (Exception e) { Debug.LogWarning("perflog write failed: " + e.Message); }
    }
}
