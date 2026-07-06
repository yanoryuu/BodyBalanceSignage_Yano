using System;
using System.Collections.Generic;
using R3;
using TMPro;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class GameView : MonoBehaviour, IGameView
    {
        [Header("UI")]
        [SerializeField] TMP_Text _scoreText;
        [SerializeField] TMP_Text _comboText;

        readonly List<IDisposable> _bindings = new();

        public void Bind(ReadOnlyReactiveProperty<int> score, ReadOnlyReactiveProperty<int> combo)
        {
            foreach (var d in _bindings) d.Dispose();
            _bindings.Clear();

            if (_scoreText != null)
                _bindings.Add(score.Subscribe(v => _scoreText.text = $"Score: {v:N0}"));
            if (_comboText != null)
                _bindings.Add(combo.Subscribe(v => _comboText.text = $"Combo: {v}"));
        }

        void OnDestroy()
        {
            foreach (var d in _bindings) d.Dispose();
        }
    }
}
