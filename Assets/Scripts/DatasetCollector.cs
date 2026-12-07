using UnityEngine;
using System.Collections.Generic;
using System.IO;
using UnityEngine.SceneManagement;

public class DatasetCollector : MonoBehaviour
{
    public static DatasetCollector Instance { get; private set; }

    private void Awake()
    {
        // If there is an instance, and it's not me, delete myself.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
        }
        else
        {
            DontDestroyOnLoad(gameObject);
            Instance = this;
        }
    }

    // transitions collected for `lastLevel` that haven't been flushed yet
    private Dictionary<string, HashSet<string>> states = new Dictionary<string, HashSet<string>>();
    // the scene the data in `states` belongs to (NOT necessarily the active scene)
    private string lastLevel = "";
    // path of the most recently requested screenshot (written asynchronously at end of frame)
    public string LastScreenshot { get; private set; }
    // hash of the current level's start state (the first state collected after NewLevel)
    private int? startHash = null;

    // State id used in dump.txt and screenshot names: "s" prefix for the start state, "w" for win states
    private string Label(StateHandler.BoardState state)
    {
        int hash = state.GetHashCode();
        return $"{(hash == startHash ? "s" : "")}{(state.isGameover ? "w" : "")}{hash}";
    }

    private static string PathFor(string level)
    {
        return $"Dataset/level_{level}";
    }

    private string Path()
    {
        return PathFor(SceneManager.GetActiveScene().name);
    }

    private int Total()
    {
        int total = 0;
        foreach (HashSet<string> set in states.Values)
        {
            total += set.Count;
        }
        return total;
    }

    // Called from StateHandler.Start, i.e. AFTER the new scene is already active.
    public void NewLevel()
    {
        Flush(); // dump the previous level's data into the previous level's folder
        lastLevel = SceneManager.GetActiveScene().name;
        startHash = null;
        print($"Started new level: {lastLevel}");
    }

    private void OnApplicationQuit()
    {
        Flush();
    }

    // Merge collected transitions into the dump file of the level they came from.
    public void Flush()
    {
        if (string.IsNullOrEmpty(lastLevel) || states.Count == 0)
        {
            states = new Dictionary<string, HashSet<string>>();
            return;
        }

        string dir = PathFor(lastLevel);
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string file = $"{dir}/dump.txt";

        // merge with existing data so restarts / sessions don't produce duplicate keys
        Dictionary<string, HashSet<string>> merged = new Dictionary<string, HashSet<string>>();
        if (File.Exists(file))
        {
            foreach (string line in File.ReadAllLines(file))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] parts = line.Split(',');
                string key = parts[0];
                if (!merged.ContainsKey(key)) merged[key] = new HashSet<string>();
                for (int i = 1; i < parts.Length; i++) merged[key].Add(parts[i]);
            }
        }
        foreach (var kv in states)
        {
            if (!merged.ContainsKey(kv.Key)) merged[kv.Key] = new HashSet<string>();
            merged[kv.Key].UnionWith(kv.Value);
        }

        List<string> keys = new List<string>(merged.Keys);
        keys.Sort(System.StringComparer.Ordinal);
        List<string> lines = new List<string>();
        foreach (string key in keys)
        {
            List<string> s = new List<string>(merged[key]);
            s.Sort(System.StringComparer.Ordinal);
            lines.Add(s.Count > 0 ? $"{key},{string.Join(",", s)}" : $"{key}");
        }
        File.WriteAllLines(file, lines);
        print($"Flushed {Total()} transitions to {file}");

        states = new Dictionary<string, HashSet<string>>();
    }

    public void Collect(StateHandler.BoardState prior, StateHandler.BoardState next)
    {
        if (!Directory.Exists(Path()))
        {
            Directory.CreateDirectory(Path());
        }

        if (prior == null) // first turn case: this is the level's start state
        {
            startHash = next.GetHashCode();
        }

        string nextLabel = Label(next);
        print($"{Total()} collected. {(prior == null ? "null" : Label(prior))} -> {nextLabel}");

        // CaptureScreenshot renders at end of frame, so only `next` is what's on screen now.
        // `prior` was already captured as `next` on the previous call (or the first-turn call).
        LastScreenshot = $"{Path()}/{nextLabel}.png";
        ScreenCapture.CaptureScreenshot(LastScreenshot);

        if (prior == null) // first turn case
        {
            return;
        }

        string priorLabel = Label(prior);
        if (!states.ContainsKey(priorLabel))
        {
            states.Add(priorLabel, new HashSet<string>());
        }
        states[priorLabel].Add(nextLabel);
    }
}
