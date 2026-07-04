using System.Collections.Generic;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class NoteObjectSpawner : MonoBehaviour
    {
        [Header("Lanes")]
        [SerializeField] Transform _laneLeft;
        [SerializeField] Transform _laneCenter;
        [SerializeField] Transform _laneRight;

        [Header("Prefabs")]
        [SerializeField] GameObject _notePrefab;
        [SerializeField] GameObject _wallPrefab;
        [SerializeField] GameObject _avoidPrefab;
        [SerializeField] GameObject _holdPrefab;

        [Header("Movement")]
        [SerializeField] float _approachSeconds = 2f;
        [SerializeField] float _spawnDepth = 10f;

        readonly Dictionary<Note, GameObject> _noteObjects = new();

        public void SpawnNote(Note note)
        {
            var prefab = SelectPrefab(note.Type);
            if (prefab == null) return;

            var origin = LaneTransform(note.Lane).position;
            var go = Instantiate(prefab, origin, Quaternion.identity, transform);
            _noteObjects[note] = go;
        }

        public void MoveNotes(float songTime)
        {
            var stale = new List<Note>();
            foreach (var pair in _noteObjects)
            {
                var note = pair.Key;
                var go = pair.Value;
                if (go == null)
                {
                    stale.Add(note);
                    continue;
                }

                float timeToTarget = note.TargetTime - songTime;
                var origin = LaneTransform(note.Lane).position;
                go.transform.position = new Vector3(
                    origin.x,
                    origin.y,
                    timeToTarget / _approachSeconds * _spawnDepth
                );
            }

            foreach (var note in stale)
                _noteObjects.Remove(note);
        }

        public void DespawnNote(Note note) => RemoveNoteObject(note);

        public void SetHoldActive(Note note, bool active)
        {
            if (!_noteObjects.TryGetValue(note, out var go) || go == null) return;
            var rend = go.GetComponent<Renderer>();
            if (rend != null)
                rend.material.color = active ? Color.cyan : Color.white;
        }

        void RemoveNoteObject(Note note)
        {
            if (_noteObjects.TryGetValue(note, out var go))
            {
                _noteObjects.Remove(note);
                if (go != null) Destroy(go);
            }
        }

        Transform LaneTransform(Lane lane) => lane switch
        {
            Lane.Left => _laneLeft,
            Lane.Right => _laneRight,
            _ => _laneCenter,
        };

        GameObject SelectPrefab(NoteType type) => type switch
        {
            NoteType.Wall => _wallPrefab,
            NoteType.Avoid => _avoidPrefab,
            NoteType.Hold => _holdPrefab,
            _ => _notePrefab,
        };
    }
}
