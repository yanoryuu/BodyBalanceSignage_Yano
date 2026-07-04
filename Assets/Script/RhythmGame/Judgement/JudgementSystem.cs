using System;
using VContainer;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class JudgementSystem
    {
        readonly JudgementSettings _settings;

        [Inject]
        public JudgementSystem(JudgementSettings settings) => _settings = settings;

        // 判定を返す（null = まだ未確定 or 安全通過）。
        // 確定時は note.State を Judged にセットする。
        public Judgement? Judge(Note note, Lane currentLane, float songTime)
        {
            return note.Type switch
            {
                NoteType.Note  => JudgeNote(note, currentLane, songTime),
                NoteType.Wall  => JudgeAvoid(note, currentLane, songTime),
                NoteType.Avoid => JudgeAvoid(note, currentLane, songTime),
                NoteType.Hold  => JudgeHold(note, currentLane, songTime),
                _              => null,
            };
        }

        // Beat Saber 型: 判定窓内でレーン一致した瞬間に確定
        Judgement? JudgeNote(Note note, Lane currentLane, float songTime)
        {
            float delta = songTime - note.TargetTime;
            if (delta < -_settings.GoodWindow) return null;

            if (delta <= _settings.GoodWindow)
            {
                if (currentLane != note.Lane) return null;
                note.State = NoteState.Judged;
                return Math.Abs(delta) <= _settings.PerfectWindow ? Judgement.Perfect : Judgement.Good;
            }

            // 窓を過ぎても一致しなかった → Miss
            note.State = NoteState.Judged;
            return Judgement.Miss;
        }

        // Wall/Avoid: 通過時にそのレーンに乗っていたら Miss、乗っていなければ安全通過（null）
        Judgement? JudgeAvoid(Note note, Lane currentLane, float songTime)
        {
            float delta = songTime - note.TargetTime;
            if (delta < -_settings.GoodWindow) return null;

            note.State = NoteState.Judged;
            return currentLane == note.Lane ? Judgement.Miss : (Judgement?)null;
        }

        // Hold: 開始窓でレーン一致 → IsHolding=true → EndTime まで維持 → 成功
        Judgement? JudgeHold(Note note, Lane currentLane, float songTime)
        {
            float deltaStart = songTime - note.TargetTime;

            if (!note.IsHolding)
            {
                if (deltaStart < -_settings.GoodWindow) return null;

                if (deltaStart <= _settings.GoodWindow)
                {
                    if (currentLane == note.Lane)
                        note.IsHolding = true;
                    return null;
                }

                // 開始窓を過ぎても握れなかった → Miss
                note.State = NoteState.Judged;
                return Judgement.Miss;
            }

            // 保持中: レーンを外したら即 Miss
            if (currentLane != note.Lane)
            {
                note.IsHolding = false;
                note.State = NoteState.Judged;
                return Judgement.Miss;
            }

            // EndTime に達したら成功
            if (songTime >= note.EndTime)
            {
                note.State = NoteState.Judged;
                return Judgement.Perfect;
            }

            return null;
        }
    }
}
