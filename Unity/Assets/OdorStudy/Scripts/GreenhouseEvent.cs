using System;
using UnityEngine;

namespace OdorStudy
{
    [DisallowMultipleComponent]
    public sealed class GreenhouseEvent : MonoBehaviour
    {
        [SerializeField] private AnimationClip motion;
        [SerializeField] private AudioSource eventAudio;

        public void SetAssets(AnimationClip clip, AudioSource source)
        {
            motion = clip;
            eventAudio = source;
        }

        internal void Begin()
        {
            if (motion == null || eventAudio == null || eventAudio.clip == null)
                throw new InvalidOperationException($"The event at {transform.parent.name} has missing media assets.");

            motion.SampleAnimation(gameObject, 0f);
            eventAudio.Play();
        }

        internal bool Tick(double elapsed)
        {
            bool complete = elapsed >= motion.length;
            motion.SampleAnimation(gameObject, complete ? motion.length : (float)elapsed);
            return complete;
        }

        internal void Stop()
        {
            if (eventAudio != null)
                eventAudio.Stop();
        }
    }
}
