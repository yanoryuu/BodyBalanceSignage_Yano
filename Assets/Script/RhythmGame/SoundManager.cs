using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class SoundManager : MonoBehaviour
    {
        [SerializeField] AudioSource _music;
        [SerializeField] AudioSource _hitSfx;
        [SerializeField] AudioSource _missSfx;

        public void PlayMusic()
        {
            _music?.Play();
        }

        public void PlayJudgementSound(Judgement judgement)
        {
            if (judgement == Judgement.Miss)
                _missSfx?.Play();
            else
                _hitSfx?.Play();
        }
    }
}
