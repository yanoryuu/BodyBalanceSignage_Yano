using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class GamePresenter : IAsyncStartable, ITickable, IDisposable
    {
        readonly IGameView _view;
        readonly NoteObjectSpawner _noteView;
        readonly SoundManager _soundManager;
        readonly GameModel _model;
        readonly LaneResolver _resolver;
        readonly JudgementSystem _judgement;
        readonly ChartData _chart;
        readonly RhythmGameSettings _settings;

        readonly List<Note> _activeNotes = new();
        double _startDspTime;
        bool _started;

        [Inject]
        public GamePresenter(
            IGameView view,
            NoteObjectSpawner noteView,
            SoundManager soundManager,
            GameModel model,
            LaneResolver resolver,
            JudgementSystem judgement,
            ChartData chart,
            RhythmGameSettings settings)
        {
            _view = view;
            _noteView = noteView;
            _soundManager = soundManager;
            _model = model;
            _resolver = resolver;
            _judgement = judgement;
            _chart = chart;
            _settings = settings;
        }

        public async UniTask StartAsync(CancellationToken cancellation)
        {
            foreach (var note in _chart.Notes)
            {
                _noteView.SpawnNote(note);
                _activeNotes.Add(note);
            }

            _view.Bind(_model.Score, _model.Combo);

            // 他コンポーネントの初期化（OSC 受信開始など）が済んだ次フレームから計時を開始する
            await UniTask.Yield(PlayerLoopTiming.Update, cancellation);

            _startDspTime = AudioSettings.dspTime;
            _soundManager.PlayMusic();
            _started = true;
        }

        public void Tick()
        {
            if (!_started) return;

            // TimingOffset: 正の値でノーツの到達が遅くなる（曲に対して譜面全体を後ろへずらす）
            float songTime = (float)(AudioSettings.dspTime - _startDspTime) - _settings.TimingOffset;
            _model.SongTime = songTime;

            _noteView.MoveNotes(songTime);

            Lane currentLane = _resolver.CurrentLane.CurrentValue;

            for (int i = _activeNotes.Count - 1; i >= 0; i--)
            {
                var note = _activeNotes[i];
                var result = _judgement.Judge(note, currentLane, songTime);

                if (note.State == NoteState.Judged)
                {
                    if (result.HasValue)
                    {
                        _model.ApplyJudgement(result.Value);
                        _soundManager.PlayJudgementSound(result.Value);
                    }
                    _noteView.DespawnNote(note);
                    _activeNotes.RemoveAt(i);
                }
                else if (note.Type == NoteType.Hold)
                {
                    _noteView.SetHoldActive(note, note.IsHolding);
                }
            }
        }

        public void Dispose()
        {
            _started = false;
            _activeNotes.Clear();
        }
    }
}
