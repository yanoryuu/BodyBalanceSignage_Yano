using System;
using System.Collections.Generic;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class GamePresenter : IStartable, ITickable, IDisposable
    {
        readonly GameView _view;
        readonly NoteObjectSpawner _noteView;
        readonly SoundManager _soundManager;
        readonly GameModel _model;
        readonly LaneResolver _resolver;
        readonly JudgementSystem _judgement;
        readonly ChartLoader _chartLoader;
        readonly TextAsset _chartCsv;

        readonly List<Note> _activeNotes = new();
        double _startDspTime;
        bool _started;

        [Inject]
        public GamePresenter(
            GameView view,
            NoteObjectSpawner noteView,
            SoundManager soundManager,
            GameModel model,
            LaneResolver resolver,
            JudgementSystem judgement,
            ChartLoader chartLoader,
            TextAsset chartCsv)
        {
            _view = view;
            _noteView = noteView;
            _soundManager = soundManager;
            _model = model;
            _resolver = resolver;
            _judgement = judgement;
            _chartLoader = chartLoader;
            _chartCsv = chartCsv;
        }

        public void Start()
        {
            var chart = _chartLoader.Load(_chartCsv);

            foreach (var note in chart.Notes)
            {
                _noteView.SpawnNote(note);
                _activeNotes.Add(note);
            }

            _view.Bind(_model.Score, _model.Combo);

            _startDspTime = AudioSettings.dspTime;
            _soundManager.PlayMusic();
            _started = true;
        }

        public void Tick()
        {
            if (!_started) return;

            float songTime = (float)(AudioSettings.dspTime - _startDspTime);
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

        public void Dispose() { }
    }
}
