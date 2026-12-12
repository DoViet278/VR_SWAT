using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRSwat.Mission
{
    [Serializable]
    public sealed class MissionLeaderboard
    {
        const string Key = "VRSwat.MainMission.Top5.v1";
        const int Capacity = 5;

        [Serializable]
        public struct Run
        {
            public int score;
            public double seconds;
        }

        [SerializeField] List<Run> runs = new();
        public IReadOnlyList<Run> Runs => runs;

        public static MissionLeaderboard Load()
        {
            var board = new MissionLeaderboard();
            if (!PlayerPrefs.HasKey(Key)) return board;
            try { JsonUtility.FromJsonOverwrite(PlayerPrefs.GetString(Key), board); }
            catch (ArgumentException) { return new MissionLeaderboard(); }
            return board;
        }

        public int RecordWin(int score, double seconds)
        {
            int index = runs.FindIndex(run => score > run.score || (score == run.score && seconds < run.seconds));
            if (index < 0) index = runs.Count;
            if (index >= Capacity) return -1;
            runs.Insert(index, new Run { score = score, seconds = seconds });
            if (runs.Count > Capacity) runs.RemoveAt(Capacity);
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
            return index;
        }
    }
}
