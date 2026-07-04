using System.Collections.Generic;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class ChartLoader
    {
        const int LaneCount = 3;

        public ChartData Load(TextAsset csv)
        {
            float bpm = 120f;
            int resolution = 4;
            float offset = 0f;

            var dataRows = new List<string>();
            foreach (var raw in csv.text.Split('\n'))
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("#"))
                    ParseMeta(line.Substring(1).Trim(), ref bpm, ref resolution, ref offset);
                else
                    dataRows.Add(line);
            }

            float secondsPerRow = 60f / bpm / resolution;
            var notes = BuildNotes(dataRows, offset, secondsPerRow);
            notes.Sort((a, b) => a.TargetTime.CompareTo(b.TargetTime));
            return new ChartData(bpm, resolution, offset, notes);
        }

        static void ParseMeta(string line, ref float bpm, ref int resolution, ref float offset)
        {
            var kv = line.Split('=');
            if (kv.Length != 2) return;
            switch (kv[0].Trim())
            {
                case "bpm":        float.TryParse(kv[1].Trim(), out bpm);        break;
                case "resolution": int.TryParse(kv[1].Trim(), out resolution);   break;
                case "offset":     float.TryParse(kv[1].Trim(), out offset);     break;
            }
        }

        static List<Note> BuildNotes(List<string> rows, float offset, float secondsPerRow)
        {
            var notes = new List<Note>();
            var holdStartRow = new int[LaneCount];
            var holdStartTime = new float[LaneCount];
            for (int i = 0; i < LaneCount; i++) holdStartRow[i] = -1;

            for (int r = 0; r < rows.Count; r++)
            {
                var cells = rows[r].Split(',');
                float rowTime = offset + r * secondsPerRow;

                for (int laneIdx = 0; laneIdx < LaneCount && laneIdx < cells.Length; laneIdx++)
                {
                    if (!int.TryParse(cells[laneIdx].Trim(), out int val)) continue;
                    var lane = (Lane)laneIdx;

                    switch (val)
                    {
                        case 1:
                            notes.Add(new Note { Lane = lane, Type = NoteType.Note, TargetTime = rowTime });
                            break;
                        case 2:
                            notes.Add(new Note { Lane = lane, Type = NoteType.Wall, TargetTime = rowTime });
                            break;
                        case 3:
                            notes.Add(new Note { Lane = lane, Type = NoteType.Avoid, TargetTime = rowTime });
                            break;
                        case 4:
                            holdStartRow[laneIdx] = r;
                            holdStartTime[laneIdx] = rowTime;
                            break;
                        case 5:
                            break; // 中継 — Note を生成しない
                        case 6:
                            if (holdStartRow[laneIdx] < 0)
                            {
                                Debug.LogError($"[ChartLoader] Hold end without start: row={r} lane={laneIdx}");
                                break;
                            }
                            notes.Add(new Note
                            {
                                Lane = lane,
                                Type = NoteType.Hold,
                                TargetTime = holdStartTime[laneIdx],
                                EndTime = rowTime,
                            });
                            holdStartRow[laneIdx] = -1;
                            break;
                    }
                }
            }

            for (int i = 0; i < LaneCount; i++)
            {
                if (holdStartRow[i] >= 0)
                    Debug.LogError($"[ChartLoader] Hold never closed: started at row={holdStartRow[i]} lane={i}");
            }

            return notes;
        }
    }
}
