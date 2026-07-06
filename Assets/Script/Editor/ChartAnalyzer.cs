using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame.Editor
{
    // AudioClip を FFT で解析し、体を左右に揺らす「振り付け」として譜面 CSV を自動生成する。
    //
    // 解析: 帯域別スペクトラルフラックス → オンセット検出（立ち上がり位置へ補正）
    //       → BPM 粗推定（自己相関）→ BPM と位相の微調整（グリッド誤差の最小化）
    // 生成: 小節ごとに曲の強度（静/普通/サビ）を判定し、強度に応じたパターン
    //       （スウェイ / 振り子 / 階段 / バースト / ホールドアンカー）でレーンを割り当てる。
    //       強アクセント → ウォール（回避）、サビのレーン移動後 → アボイドも配置する。
    public static class ChartAnalyzer
    {
        const int FrameSize = 1024;
        const int Hop = 512;
        const int Resolution = 4;         // 16分音符グリッド（行/拍）
        const int BeatsPerMeasure = 4;
        const float SustainRatio = 0.35f; // ホールド化とみなす持続音の RMS 残存率

        public sealed class Options
        {
            public float Sensitivity = 1f;        // 大きいほどオンセットを拾いやすい
            public float MinNoteGapBeats = 0.5f;  // ノーツ間の最小間隔（拍）
            public float MinLaneChangeBeats = 1f; // レーン移動の最小間隔（拍）
            public bool GenerateHolds = true;
            public float HoldMinGapBeats = 1f;    // 次のオンセットまでこの拍数以上空いていたらホールド候補
            public bool GenerateWalls = true;
            public float WallIntervalBeats = 8f;  // ウォールの最小間隔（拍）
            public bool GenerateAvoids = true;
            public float TimingOffsetSec = 0f;    // 譜面全体の時間補正（負でノーツが早くなる）
            public int Seed = 12345;              // パターン抽選の乱数シード
            public string OutputDir = "Assets/Chart";
        }

        public sealed class Result
        {
            public bool Success;
            public string Report;
            public TextAsset Chart;
        }

        enum Band { Low, Mid, High }

        struct Onset
        {
            public float Time;
            public float Strength;
            public Band Band;
        }

        public static Result Analyze(AudioClip clip, Options opt)
        {
            try
            {
                clip = EnsureReadable(clip);
                var mono = LoadMono(clip, out int sampleRate);
                if (mono == null || mono.Length < FrameSize * 4)
                    return Fail("音声データを読み込めませんでした。インポート設定を確認してください。");

                float hopSec = (float)Hop / sampleRate;

                ComputeFlux(mono, sampleRate, out var fluxLow, out var fluxMid, out var fluxHigh, out var rms);

                var fluxAll = new float[fluxLow.Length];
                for (int i = 0; i < fluxAll.Length; i++)
                    fluxAll[i] = fluxLow[i] + fluxMid[i] + fluxHigh[i];

                var onsets = new List<Onset>();
                onsets.AddRange(PickOnsets(fluxLow, hopSec, opt.Sensitivity, Band.Low));
                onsets.AddRange(PickOnsets(fluxMid, hopSec, opt.Sensitivity, Band.Mid));
                onsets.AddRange(PickOnsets(fluxHigh, hopSec, opt.Sensitivity, Band.High));
                if (onsets.Count < 8)
                    return Fail($"オンセットが {onsets.Count} 個しか検出できませんでした。感度を上げてみてください。");
                onsets.Sort((a, b) => a.Time.CompareTo(b.Time));

                EditorUtility.DisplayProgressBar("音楽解析", "テンポ・位相を推定中", 0.8f);
                var (bpm, phase, errMs) = EstimateTempo(fluxAll, onsets, hopSec);
                float beatDur = 60f / bpm;
                float rowDur = beatDur / Resolution;

                var events = QuantizeToGrid(onsets, phase, beatDur);
                int downbeatRow = EstimateDownbeat(events) * Resolution;

                var rng = new System.Random(opt.Seed);
                var measures = AnalyzeMeasures(events, rms, hopSec, downbeatRow, rowDur, phase, rng, opt);
                var grid = EmitChart(events, measures, downbeatRow, beatDur, opt, rms, hopSec,
                    out int noteCount, out int holdCount, out int wallCount, out int avoidCount);
                if (grid.Count == 0)
                    return Fail("配置できるノーツがありませんでした。感度や最小間隔を調整してください。");

                float writtenOffset = phase + opt.TimingOffsetSec;
                string clampNote = "";
                if (writtenOffset < 0f)
                {
                    writtenOffset = 0f;
                    clampNote = "\n（オフセットが負になったため 0 に切り上げました）";
                }

                var csv = WriteCsv(clip, opt, bpm, writtenOffset, grid);

                var tierCount = new int[3];
                foreach (var m in measures) tierCount[m.Tier]++;
                var patternUse = measures.GroupBy(x => x.Kind)
                    .OrderByDescending(g => g.Count())
                    .Select(g => $"{PatternName(g.Key)} {g.Count()}");

                var report =
                    $"BPM 推定: {bpm:0.##} / オフセット: {writtenOffset:0.00}s / グリッド誤差: 平均 {errMs:0} ms\n" +
                    $"セクション: 静 {tierCount[0]} / 普通 {tierCount[1]} / サビ {tierCount[2]} 小節\n" +
                    $"パターン: {string.Join(" / ", patternUse)}\n" +
                    $"生成: ノーツ {noteCount} / ホールド {holdCount} / ウォール {wallCount} / アボイド {avoidCount}\n" +
                    $"出力: {AssetDatabase.GetAssetPath(csv)}{clampNote}";
                Debug.Log($"[ChartAnalyzer] {report}");
                return new Result { Success = true, Report = report, Chart = csv };
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static Result Fail(string message)
        {
            Debug.LogError($"[ChartAnalyzer] {message}");
            return new Result { Success = false, Report = message };
        }

        // ---- 音声読み込み ----

        static AudioClip EnsureReadable(AudioClip clip)
        {
            var path = AssetDatabase.GetAssetPath(clip);
            if (AssetImporter.GetAtPath(path) is AudioImporter importer)
            {
                var s = importer.defaultSampleSettings;
                if (s.loadType != AudioClipLoadType.DecompressOnLoad)
                {
                    s.loadType = AudioClipLoadType.DecompressOnLoad;
                    importer.defaultSampleSettings = s;
                    importer.SaveAndReimport();
                    clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                }
            }
            return clip;
        }

        static float[] LoadMono(AudioClip clip, out int sampleRate)
        {
            sampleRate = clip.frequency;
            clip.LoadAudioData();

            var data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0)) return null;

            if (clip.channels == 1) return data;

            var mono = new float[clip.samples];
            int ch = clip.channels;
            for (int i = 0; i < mono.Length; i++)
            {
                float sum = 0f;
                for (int c = 0; c < ch; c++) sum += data[i * ch + c];
                mono[i] = sum / ch;
            }
            return mono;
        }

        // ---- スペクトラルフラックス（帯域別）----

        static void ComputeFlux(float[] mono, int sampleRate,
            out float[] fluxLow, out float[] fluxMid, out float[] fluxHigh, out float[] rms)
        {
            int frames = (mono.Length - FrameSize) / Hop;
            fluxLow = new float[frames];
            fluxMid = new float[frames];
            fluxHigh = new float[frames];
            rms = new float[frames];

            float binHz = (float)sampleRate / FrameSize;
            int lowA = BinOf(30f, binHz), lowB = BinOf(160f, binHz);
            int midA = BinOf(160f, binHz), midB = BinOf(2000f, binHz);
            int highA = BinOf(4000f, binHz), highB = Mathf.Min(BinOf(11000f, binHz), FrameSize / 2 - 1);

            var window = new float[FrameSize];
            for (int i = 0; i < FrameSize; i++)
                window[i] = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * i / (FrameSize - 1))); // ハン窓

            var re = new float[FrameSize];
            var im = new float[FrameSize];
            var mag = new float[FrameSize / 2];
            var prev = new float[FrameSize / 2];

            for (int f = 0; f < frames; f++)
            {
                if (f % 1000 == 0)
                    EditorUtility.DisplayProgressBar("音楽解析", $"スペクトル解析中 {f}/{frames}", (float)f / frames);

                int offset = f * Hop;
                float sq = 0f;
                for (int i = 0; i < FrameSize; i++)
                {
                    float s = mono[offset + i];
                    sq += s * s;
                    re[i] = s * window[i];
                    im[i] = 0f;
                }
                rms[f] = Mathf.Sqrt(sq / FrameSize);

                Fft(re, im);
                for (int k = 0; k < FrameSize / 2; k++)
                    mag[k] = Mathf.Sqrt(re[k] * re[k] + im[k] * im[k]);

                fluxLow[f] = BandFlux(mag, prev, lowA, lowB);
                fluxMid[f] = BandFlux(mag, prev, midA, midB);
                fluxHigh[f] = BandFlux(mag, prev, highA, highB);
                Array.Copy(mag, prev, mag.Length);
            }
        }

        static int BinOf(float hz, float binHz) => Mathf.Max(1, (int)(hz / binHz));

        static float BandFlux(float[] mag, float[] prev, int a, int b)
        {
            float sum = 0f;
            for (int k = a; k <= b; k++)
            {
                float d = mag[k] - prev[k];
                if (d > 0f) sum += d;
            }
            return sum;
        }

        static void Fft(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j |= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                float ang = -2f * Mathf.PI / len;
                float wRe = Mathf.Cos(ang), wIm = Mathf.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float curRe = 1f, curIm = 0f;
                    int half = len / 2;
                    for (int k = 0; k < half; k++)
                    {
                        int a = i + k, b = i + k + half;
                        float tRe = re[b] * curRe - im[b] * curIm;
                        float tIm = re[b] * curIm + im[b] * curRe;
                        re[b] = re[a] - tRe; im[b] = im[a] - tIm;
                        re[a] += tRe; im[a] += tIm;
                        float nRe = curRe * wRe - curIm * wIm;
                        curIm = curRe * wIm + curIm * wRe;
                        curRe = nRe;
                    }
                }
            }
        }

        // ---- オンセット検出（移動平均しきい値 + 極大値）----

        static List<Onset> PickOnsets(float[] flux, float hopSec, float sensitivity, Band band)
        {
            var onsets = new List<Onset>();
            int w = Mathf.Max(1, (int)(0.5f / hopSec)); // 前後 0.5 秒の移動平均
            float thresholdScale = 1.5f / Mathf.Max(sensitivity, 0.01f);
            float lastTime = -999f;

            for (int i = 2; i < flux.Length - 2; i++)
            {
                int a = Mathf.Max(0, i - w), b = Mathf.Min(flux.Length - 1, i + w);
                float mean = 0f;
                for (int k = a; k <= b; k++) mean += flux[k];
                mean /= b - a + 1;

                float th = mean * thresholdScale + 1e-4f;
                bool isPeak = flux[i] > th
                    && flux[i] >= flux[i - 1] && flux[i] >= flux[i + 1]
                    && flux[i] >= flux[i - 2] && flux[i] >= flux[i + 2];

                float t = i * hopSec;
                if (isPeak && t - lastTime >= 0.1f)
                {
                    // フラックスのピークは実際のアタックより遅れて出るため、立ち上がり開始まで遡る
                    int j = i;
                    while (j > 0 && j > i - 4 && flux[j - 1] < flux[j]) j--;
                    onsets.Add(new Onset { Time = j * hopSec, Strength = flux[i] / th, Band = band });
                    lastTime = t;
                }
            }
            return onsets;
        }

        // ---- BPM / 位相推定 ----

        // 自己相関で粗く BPM を出したあと、±3% の範囲で BPM と位相を微調整して
        // オンセットの 16 分グリッドからのずれを最小化する（系統的な遅れ・テンポドリフト対策）。
        static (float bpm, float phase, float errMs) EstimateTempo(float[] fluxAll, List<Onset> onsets, float hopSec)
        {
            float coarse = EstimateBpm(fluxAll, hopSec);
            float bestBpm = coarse, bestPhase = 0f, bestErr = float.MaxValue, bestScore = float.MaxValue;

            for (int s = -60; s <= 60; s++)
            {
                float bpm = coarse * (1f + s * 0.0005f); // ±3% を 0.05% 刻みで探索
                float beat = 60f / bpm;
                float phase = EstimatePhase(onsets, beat);
                phase += WeightedMedianResidual(onsets, beat, phase);
                float err = GridError(onsets, beat, phase);
                float score = err / (beat / Resolution); // グリッド幅で正規化して比較
                if (score < bestScore)
                {
                    bestScore = score;
                    bestErr = err;
                    bestBpm = bpm;
                    bestPhase = phase;
                }
            }

            float beatDur = 60f / bestBpm;
            bestPhase %= beatDur;
            if (bestPhase < 0f) bestPhase += beatDur;
            return (Mathf.Round(bestBpm * 100f) / 100f, bestPhase, bestErr * 1000f);
        }

        static float EstimateBpm(float[] flux, float hopSec)
        {
            float mean = flux.Average();
            var x = new float[flux.Length];
            for (int i = 0; i < x.Length; i++) x[i] = Mathf.Max(0f, flux[i] - mean);

            int lagMin = Mathf.Max(1, (int)(60f / 200f / hopSec)); // 200 BPM
            int lagMax = Mathf.Min(x.Length / 2, (int)(60f / 60f / hopSec)); // 60 BPM

            float bestScore = 0f;
            int bestLag = lagMin;
            for (int lag = lagMin; lag <= lagMax; lag++)
            {
                float score = 0f;
                for (int i = 0; i + lag < x.Length; i++)
                    score += x[i] * x[i + lag];
                // 倍テンポの相関も加点して安定させる
                if (lag * 2 <= lagMax)
                {
                    for (int i = 0; i + lag * 2 < x.Length; i += 2)
                        score += 0.5f * x[i] * x[i + lag * 2];
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    bestLag = lag;
                }
            }

            float bpm = 60f / (bestLag * hopSec);
            while (bpm < 80f) bpm *= 2f;
            while (bpm >= 160f) bpm /= 2f;
            return bpm;
        }

        static float EstimatePhase(List<Onset> onsets, float beatDur)
        {
            const int bins = 32;
            var score = new float[bins];
            foreach (var o in onsets)
            {
                float p = o.Time % beatDur / beatDur;
                score[(int)(p * bins) % bins] += o.Strength;
            }
            int best = 0;
            for (int i = 1; i < bins; i++)
                if (score[i] > score[best]) best = i;
            return (best + 0.5f) / bins * beatDur;
        }

        // グリッド行からの符号付きずれの加重中央値（= 系統的な遅れ / 進みの補正量）
        static float WeightedMedianResidual(List<Onset> onsets, float beatDur, float phase)
        {
            float rowDur = beatDur / Resolution;
            var list = new List<(float err, float w)>(onsets.Count);
            float total = 0f;
            foreach (var o in onsets)
            {
                float d = o.Time - phase;
                float r = d - Mathf.Round(d / rowDur) * rowDur;
                list.Add((r, o.Strength));
                total += o.Strength;
            }
            list.Sort((a, b) => a.err.CompareTo(b.err));
            float acc = 0f;
            foreach (var (err, wgt) in list)
            {
                acc += wgt;
                if (acc >= total * 0.5f) return err;
            }
            return 0f;
        }

        static float GridError(List<Onset> onsets, float beatDur, float phase)
        {
            float rowDur = beatDur / Resolution;
            float sum = 0f, wsum = 0f;
            foreach (var o in onsets)
            {
                float d = o.Time - phase;
                float r = d - Mathf.Round(d / rowDur) * rowDur;
                sum += Mathf.Abs(r) * o.Strength;
                wsum += o.Strength;
            }
            return wsum > 0f ? sum / wsum : float.MaxValue;
        }

        // ---- グリッド量子化 ----

        struct GridEvent
        {
            public int Row;
            public float Time;
            public float Strength;
            public Band Band;
        }

        static List<GridEvent> QuantizeToGrid(List<Onset> onsets, float phase, float beatDur)
        {
            float rowDur = beatDur / Resolution;
            var byRow = new Dictionary<int, GridEvent>();

            foreach (var o in onsets)
            {
                int row = Mathf.RoundToInt((o.Time - phase) / rowDur);
                if (row < 0) continue;

                if (byRow.TryGetValue(row, out var prev))
                {
                    // 同一行に複数帯域が重なったら強度を合算し、強い方の帯域を採用
                    byRow[row] = new GridEvent
                    {
                        Row = row,
                        Time = phase + row * rowDur,
                        Strength = prev.Strength + o.Strength,
                        Band = o.Strength > prev.Strength ? o.Band : prev.Band,
                    };
                }
                else
                {
                    byRow[row] = new GridEvent
                    {
                        Row = row,
                        Time = phase + row * rowDur,
                        Strength = o.Strength,
                        Band = o.Band,
                    };
                }
            }
            return byRow.Values.OrderBy(e => e.Row).ToList();
        }

        // 拍上のイベント強度（低域を重視）から小節頭の拍位置を推定する
        static int EstimateDownbeat(List<GridEvent> events)
        {
            var score = new float[BeatsPerMeasure];
            foreach (var e in events)
            {
                if (e.Row % Resolution != 0) continue;
                float w = e.Strength * (e.Band == Band.Low ? 1.5f : 1f);
                score[e.Row / Resolution % BeatsPerMeasure] += w;
            }
            int best = 0;
            for (int i = 1; i < BeatsPerMeasure; i++)
                if (score[i] > score[best]) best = i;
            return best;
        }

        // ---- 小節解析（強度 → パターン割り当て）----

        enum Pattern { SwayWide, Sway, Pendulum, Stairs, Burst, HoldAnchor }

        sealed class Measure
        {
            public int Tier;      // 0=静 1=普通 2=サビ
            public Pattern Kind;
            public int Dir;       // +1: 右スタート / -1: 左スタート
            public float Intensity;
        }

        static readonly Pattern[][] PatternPools =
        {
            new[] { Pattern.SwayWide, Pattern.HoldAnchor, Pattern.Pendulum },               // 静
            new[] { Pattern.Sway, Pattern.Pendulum, Pattern.SwayWide, Pattern.HoldAnchor }, // 普通
            new[] { Pattern.Sway, Pattern.Stairs, Pattern.Burst, Pattern.Pendulum },        // サビ
        };

        static string PatternName(Pattern p) => p switch
        {
            Pattern.SwayWide => "ワイドスウェイ",
            Pattern.Sway => "スウェイ",
            Pattern.Pendulum => "振り子",
            Pattern.Stairs => "階段",
            Pattern.Burst => "バースト",
            Pattern.HoldAnchor => "ホールド",
            _ => p.ToString(),
        };

        static int Side(int dir) => dir > 0 ? 2 : 0;

        // パターンごとの「その拍に体があるべきレーン」
        static int TargetLane(Measure m, int beat) => m.Kind switch
        {
            Pattern.SwayWide => beat < 2 ? Side(m.Dir) : Side(-m.Dir),                       // 2拍ごとに左右
            Pattern.Sway => beat % 2 == 0 ? Side(m.Dir) : Side(-m.Dir),                      // 毎拍左右
            Pattern.Pendulum => beat % 2 == 1 ? 1 : beat == 0 ? Side(m.Dir) : Side(-m.Dir),  // 端→中央→反対端→中央
            Pattern.Stairs => beat == 0 ? Side(-m.Dir) : beat == 1 ? 1 : Side(m.Dir),        // 階段状に横断
            Pattern.Burst => beat < 2 ? Side(m.Dir) : Side(-m.Dir),                          // 片側で連打→反対側
            Pattern.HoldAnchor => beat < 3 ? Side(m.Dir) : 1,                                // 片側ホールド→中央
            _ => 1,
        };

        static Measure[] AnalyzeMeasures(List<GridEvent> events, float[] rms, float hopSec,
            int downbeatRow, float rowDur, float phase, System.Random rng, Options opt)
        {
            int rowsPerMeasure = Resolution * BeatsPerMeasure;
            int maxRow = events[events.Count - 1].Row;
            int count = Mathf.Max(1, FloorDiv(maxRow - downbeatRow, rowsPerMeasure) + 1);

            // オンセット密度と平均音量から小節ごとの強度を出す
            var density = new float[count];
            foreach (var e in events)
            {
                int mi = Mathf.Clamp(FloorDiv(e.Row - downbeatRow, rowsPerMeasure), 0, count - 1);
                density[mi] += e.Strength;
            }

            var energy = new float[count];
            for (int mi = 0; mi < count; mi++)
            {
                float t0 = phase + (downbeatRow + mi * rowsPerMeasure) * rowDur;
                int a = Mathf.Clamp((int)(t0 / hopSec), 0, rms.Length - 1);
                int b = Mathf.Clamp((int)((t0 + rowsPerMeasure * rowDur) / hopSec), 0, rms.Length - 1);
                float sum = 0f;
                for (int i = a; i <= b; i++) sum += rms[i];
                energy[mi] = sum / (b - a + 1);
            }

            float dRef = Mathf.Max(Percentile(density.ToList(), 0.9f), 1e-4f);
            float eRef = Mathf.Max(Percentile(energy.ToList(), 0.9f), 1e-4f);

            var measures = new Measure[count];
            var intensities = new List<float>(count);
            for (int mi = 0; mi < count; mi++)
            {
                float it = 0.5f * Mathf.Clamp01(density[mi] / dRef) + 0.5f * Mathf.Clamp01(energy[mi] / eRef);
                measures[mi] = new Measure { Intensity = it };
                intensities.Add(it);
            }

            float t1 = Percentile(intensities.ToList(), 0.4f);
            float t2 = Percentile(intensities.ToList(), 0.75f);

            var prevKind = (Pattern)(-1);
            int repeat = 0;
            int dir = rng.Next(2) == 0 ? 1 : -1;
            for (int mi = 0; mi < count; mi++)
            {
                var m = measures[mi];
                m.Tier = m.Intensity >= t2 ? 2 : m.Intensity >= t1 ? 1 : 0;

                var pool = PatternPools[m.Tier];
                var kind = pool[rng.Next(pool.Length)];
                if (kind == prevKind)
                {
                    // 同じパターンは最大 2 小節まで
                    if (++repeat >= 2)
                    {
                        kind = pool[(Array.IndexOf(pool, kind) + 1) % pool.Length];
                        repeat = 0;
                    }
                }
                else repeat = 0;
                if (!opt.GenerateHolds && kind == Pattern.HoldAnchor) kind = Pattern.SwayWide;
                prevKind = kind;

                dir = rng.Next(4) == 0 ? dir : -dir; // 基本は毎小節スタート側を反転、たまに継続
                m.Kind = kind;
                m.Dir = dir;
            }
            return measures;
        }

        // ---- 譜面生成 ----
        // 譜面の値: 1=Note 2=Wall 3=Avoid 4=HoldStart 5=Hold中継 6=HoldEnd（ChartLoader 準拠）

        static Dictionary<int, (int lane, int value)> EmitChart(
            List<GridEvent> events, Measure[] measures, int downbeatRow,
            float beatDur, Options opt, float[] rms, float hopSec,
            out int noteCount, out int holdCount, out int wallCount, out int avoidCount)
        {
            noteCount = holdCount = wallCount = avoidCount = 0;
            var grid = new Dictionary<int, (int, int)>();
            if (events.Count == 0) return grid;

            float rowDur = beatDur / Resolution;
            int rowsPerMeasure = Resolution * BeatsPerMeasure;
            float accentTh = Percentile(events.Select(e => e.Strength).ToList(), 0.85f);

            int lane = 1; // 0=Left 1=Center 2=Right
            int curMeasure = int.MinValue;
            bool measureHoldDone = false;
            float lastNoteTime = -999f, lastChangeTime = -999f, lastWallTime = -999f, lastAvoidTime = -999f;

            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (grid.ContainsKey(e.Row)) continue;

                int rel = e.Row - downbeatRow;
                int mi = FloorDiv(rel, rowsPerMeasure);
                int beat = ((rel % rowsPerMeasure) + rowsPerMeasure) % rowsPerMeasure / Resolution;
                var m = measures[Mathf.Clamp(mi, 0, measures.Length - 1)];

                if (mi != curMeasure)
                {
                    curMeasure = mi;
                    measureHoldDone = false;
                    // 前小節の終端から遠いレーンで始まるパターンは反転して繋げる（急な横っ飛び防止）
                    if (Mathf.Abs(TargetLane(m, beat) - lane) == 2 && e.Time - lastNoteTime < beatDur)
                        m.Dir = -m.Dir;
                }

                float minGap = (m.Kind == Pattern.Burst
                    ? Mathf.Min(opt.MinNoteGapBeats, 0.5f)
                    : opt.MinNoteGapBeats) * beatDur;
                if (e.Time - lastNoteTime < minGap) continue;

                int target = TargetLane(m, beat);
                if (target != lane && e.Time - lastChangeTime < opt.MinLaneChangeBeats * beatDur)
                    target = lane; // 物理的に間に合わない移動はキャンセル

                // 強アクセント（小節頭）→ ウォール。今いるレーンに出して隣へ逃げさせる
                if (opt.GenerateWalls && m.Tier >= 1 && beat == 0
                    && e.Strength >= accentTh
                    && e.Time - lastWallTime >= opt.WallIntervalBeats * beatDur
                    && e.Time - lastNoteTime >= beatDur)
                {
                    grid[e.Row] = (lane, 2);
                    wallCount++;
                    lane = lane == 1 ? Side(m.Dir) : 1;
                    lastWallTime = lastNoteTime = lastChangeTime = e.Time;
                    continue;
                }

                // ホールドアンカー: 小節の頭で 3 拍弱のホールドを置き、体を片側に預けさせる
                if (opt.GenerateHolds && m.Kind == Pattern.HoldAnchor && !measureHoldDone && beat <= 1)
                {
                    int endRow = downbeatRow + mi * rowsPerMeasure + 11; // 2.75 拍目まで
                    int holdRows = endRow - e.Row;
                    if (holdRows >= Resolution && SpanFree(grid, e.Row, holdRows))
                    {
                        if (target != lane) { lane = target; lastChangeTime = e.Time; }
                        PlaceHold(grid, e.Row, holdRows, lane);
                        holdCount++;
                        measureHoldDone = true;
                        lastNoteTime = e.Time + holdRows * rowDur;
                        continue;
                    }
                }

                // 持続音（静かなセクションでは長い隙間だけでも）→ ホールド
                float nextTime = i + 1 < events.Count ? events[i + 1].Time : e.Time + 4f * beatDur;
                float gap = nextTime - e.Time;
                if (opt.GenerateHolds && gap >= opt.HoldMinGapBeats * beatDur)
                {
                    int holdRows = Mathf.Clamp(
                        Mathf.FloorToInt((gap / beatDur - 0.5f) * Resolution),
                        Resolution, 4 * Resolution);
                    if ((IsSustained(rms, hopSec, e.Time, holdRows * rowDur) || m.Tier == 0)
                        && SpanFree(grid, e.Row, holdRows))
                    {
                        if (target != lane) { lane = target; lastChangeTime = e.Time; }
                        PlaceHold(grid, e.Row, holdRows, lane);
                        holdCount++;
                        lastNoteTime = e.Time + holdRows * rowDur;
                        continue;
                    }
                }

                // 通常ノーツ
                int prevLane = lane;
                if (target != lane) { lane = target; lastChangeTime = e.Time; }
                grid[e.Row] = (lane, 1);
                noteCount++;
                lastNoteTime = e.Time;

                // サビ: 移動で空けたレーンに 1 拍後のアボイドを置いて「戻れない」緊張感を出す
                if (opt.GenerateAvoids && m.Tier == 2 && prevLane != lane
                    && e.Time - lastAvoidTime >= 8f * beatDur && beat < BeatsPerMeasure - 1)
                {
                    int aRow = e.Row + Resolution;
                    if (!grid.ContainsKey(aRow) && TargetLane(m, beat + 1) != prevLane)
                    {
                        grid[aRow] = (prevLane, 3);
                        avoidCount++;
                        lastAvoidTime = e.Time;
                    }
                }
            }
            return grid;
        }

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        static bool SpanFree(Dictionary<int, (int lane, int value)> grid, int startRow, int rows)
        {
            for (int r = startRow; r <= startRow + rows; r++)
                if (grid.ContainsKey(r)) return false;
            return true;
        }

        static void PlaceHold(Dictionary<int, (int lane, int value)> grid, int startRow, int rows, int lane)
        {
            grid[startRow] = (lane, 4);
            for (int r = 1; r < rows; r++)
                grid[startRow + r] = (lane, 5);
            grid[startRow + rows] = (lane, 6);
        }

        // オンセット直後の音量に対して、ホールド区間の平均音量が一定割合残っていれば「持続音」とみなす
        static bool IsSustained(float[] rms, float hopSec, float start, float duration)
        {
            int a = Mathf.Clamp((int)(start / hopSec), 0, rms.Length - 1);
            int b = Mathf.Clamp((int)((start + duration) / hopSec), 0, rms.Length - 1);
            if (b <= a) return false;

            // アタック直後 0.1 秒のピークを基準にする
            float baseLevel = 0f;
            int attackEnd = Mathf.Min(b, a + Mathf.Max(1, (int)(0.1f / hopSec)));
            for (int i = a; i <= attackEnd; i++)
                baseLevel = Mathf.Max(baseLevel, rms[i]);
            if (baseLevel < 1e-3f) return false;

            float sum = 0f;
            for (int i = a; i <= b; i++) sum += rms[i];
            return sum / (b - a + 1) >= baseLevel * SustainRatio;
        }

        static float Percentile(List<float> values, float p)
        {
            values.Sort();
            return values[Mathf.Clamp((int)(values.Count * p), 0, values.Count - 1)];
        }

        // ---- CSV 出力 ----

        static TextAsset WriteCsv(AudioClip clip, Options opt, float bpm, float offset,
            Dictionary<int, (int lane, int value)> grid)
        {
            int maxRow = grid.Keys.Max();
            var sb = new StringBuilder();
            sb.AppendLine($"# {clip.name} から自動生成 (ChartAnalyzer)");
            sb.AppendLine($"#bpm={bpm:0.##}");
            sb.AppendLine($"#resolution={Resolution}");
            sb.AppendLine($"#offset={offset:0.###}");

            for (int r = 0; r <= maxRow; r++)
            {
                var cells = new[] { 0, 0, 0 };
                if (grid.TryGetValue(r, out var e))
                    cells[e.lane] = e.value;
                sb.AppendLine($"{cells[0]},{cells[1]},{cells[2]}");
            }

            Directory.CreateDirectory(opt.OutputDir);
            var path = $"{opt.OutputDir}/{Sanitize(clip.name)}_auto.csv";
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        }

        static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }
    }
}
