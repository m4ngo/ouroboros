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
    private Dictionary<int, HashSet<int>> states = new Dictionary<int, HashSet<int>>();
    // the scene the data in `states` belongs to (NOT necessarily the active scene)
    private string lastLevel = "";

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
        foreach (HashSet<int> set in states.Values)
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
        print($"Started new level: {lastLevel}");
    }

    private void OnApplicationQuit()
    {
        Flush();
    }

    // Merge collected transitions into the dump file of the level they came from.
    private void Flush()
    {
        if (string.IsNullOrEmpty(lastLevel) || states.Count == 0)
        {
            states = new Dictionary<int, HashSet<int>>();
            return;
        }

        string dir = PathFor(lastLevel);
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string file = $"{dir}/dump.txt";

        // merge with existing data so restarts / sessions don't produce duplicate keys
        Dictionary<int, HashSet<int>> merged = new Dictionary<int, HashSet<int>>();
        if (File.Exists(file))
        {
            foreach (string line in File.ReadAllLines(file))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] parts = line.Split(',');
                int key = int.Parse(parts[0]);
                if (!merged.ContainsKey(key)) merged[key] = new HashSet<int>();
                for (int i = 1; i < parts.Length; i++) merged[key].Add(int.Parse(parts[i]));
            }
        }
        foreach (var kv in states)
        {
            if (!merged.ContainsKey(kv.Key)) merged[kv.Key] = new HashSet<int>();
            merged[kv.Key].UnionWith(kv.Value);
        }

        List<int> keys = new List<int>(merged.Keys);
        keys.Sort();
        List<string> lines = new List<string>();
        foreach (int key in keys)
        {
            List<int> s = new List<int>(merged[key]);
            s.Sort();
            lines.Add(s.Count > 0 ? $"{key},{string.Join(",", s)}" : $"{key}");
        }
        File.WriteAllLines(file, lines);
        print($"Flushed {Total()} transitions to {file}");

        states = new Dictionary<int, HashSet<int>>();
    }

    public void Collect(StateHandler.BoardState prior, StateHandler.BoardState next)
    {
        if (!Directory.Exists(Path()))
        {
            Directory.CreateDirectory(Path());
        }

        int nextHash = next.GetHashCode();
        print($"{Total()} collected. {(prior == null ? "null" : prior.GetHashCode().ToString())} -> {nextHash}");

        // CaptureScreenshot renders at end of frame, so only `next` is what's on screen now.
        // `prior` was already captured as `next` on the previous call (or the first-turn call).
        ScreenCapture.CaptureScreenshot($"{Path()}/{nextHash}.png");

        if (prior == null) // first turn case
        {
            return;
        }

        int priorHash = prior.GetHashCode();
        if (!states.ContainsKey(priorHash))
        {
            states.Add(priorHash, new HashSet<int>());
        }
        states[priorHash].Add(nextHash);
    }
}
