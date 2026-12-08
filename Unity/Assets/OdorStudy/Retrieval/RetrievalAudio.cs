using System;
using UnityEngine;

namespace OdorStudy.Retrieval
{
    internal sealed class RetrievalAudio : IDisposable
    {
        private const int Channels = 2;
        private const double ToneSeconds = 0.5;
        private const double ToneFrequencyHz = 500;
        private const double TonePeak = 0.16;
        private const double RampSeconds = 0.01;
        private const double NoiseRms = 0.012;
        private const int NoiseSeed = 4201;

        private AudioClip leftTone;
        private AudioClip rightTone;
        private AudioClip pinkNoise;
        private AudioSource toneSource;
        private AudioSource noiseSource;

        internal RetrievalAudio(GameObject host, bool muted)
        {
            if (muted)
                return;

            int sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate <= 0)
                throw new InvalidOperationException("The system did not provide an audio sample rate.");

            try
            {
                leftTone = CreateClip("Left cue", BuildTone(sampleRate, false), sampleRate);
                rightTone = CreateClip("Right cue", BuildTone(sampleRate, true), sampleRate);
                pinkNoise = CreateClip("Pink noise mask", BuildPinkNoise(sampleRate), sampleRate);
                toneSource = AddSource(host);
                noiseSource = AddSource(host);
                noiseSource.clip = pinkNoise;
                noiseSource.loop = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void StartNoise()
        {
            if (noiseSource != null && !noiseSource.isPlaying)
                noiseSource.Play();
        }

        internal double ScheduleTone(bool right, double leadSeconds)
        {
            if (toneSource == null)
                return -1;

            if (leadSeconds < 0 || double.IsNaN(leadSeconds) || double.IsInfinity(leadSeconds))
                throw new ArgumentOutOfRangeException(nameof(leadSeconds));

            toneSource.Stop();
            toneSource.clip = right ? rightTone : leftTone;
            double start = AudioSettings.dspTime + leadSeconds;
            toneSource.PlayScheduled(start);
            return start;
        }

        internal void StopTone()
        {
            if (toneSource != null)
                toneSource.Stop();
        }

        internal void Stop()
        {
            StopTone();
            if (noiseSource != null)
                noiseSource.Stop();
        }

        public void Dispose()
        {
            Stop();
            UnityEngine.Object.Destroy(toneSource);
            UnityEngine.Object.Destroy(noiseSource);
            UnityEngine.Object.Destroy(leftTone);
            UnityEngine.Object.Destroy(rightTone);
            UnityEngine.Object.Destroy(pinkNoise);
            toneSource = null;
            noiseSource = null;
            leftTone = null;
            rightTone = null;
            pinkNoise = null;
        }

        private static AudioSource AddSource(GameObject host)
        {
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.panStereo = 0;
            source.bypassEffects = true;
            source.bypassListenerEffects = true;
            source.bypassReverbZones = true;
            return source;
        }

        private static AudioClip CreateClip(string name, float[] data, int sampleRate)
        {
            var clip = AudioClip.Create(name, data.Length / Channels, Channels, sampleRate, false);
            if (clip.SetData(data, 0))
                return clip;

            UnityEngine.Object.Destroy(clip);
            throw new InvalidOperationException("Could not initialize retrieval audio: " + name);
        }

        private static float[] BuildTone(int sampleRate, bool right)
        {
            int frames = (int)Math.Round(sampleRate * ToneSeconds);
            int rampFrames = Math.Max(1, (int)Math.Round(sampleRate * RampSeconds));
            int channel = right ? 1 : 0;
            var samples = new float[frames * Channels];
            for (int frame = 0; frame < frames; frame++)
            {
                int edgeDistance = Math.Min(frame, frames - 1 - frame);
                double ramp = Math.Min(1, edgeDistance / (double)rampFrames);
                double envelope = 0.5 - 0.5 * Math.Cos(Math.PI * ramp);
                double phase = 2 * Math.PI * ToneFrequencyHz * frame / sampleRate;
                samples[frame * Channels + channel] = (float)(TonePeak * envelope * Math.Sin(phase));
            }
            return samples;
        }

        private static float[] BuildPinkNoise(int sampleRate)
        {
            int frames = 1;
            while (frames < sampleRate * 8)
                frames <<= 1;

            var samples = new float[frames * Channels];
            var real = new double[frames];
            var imaginary = new double[frames];
            var random = new System.Random(NoiseSeed);
            for (int channel = 0; channel < Channels; channel++)
            {
                Array.Clear(real, 0, frames);
                Array.Clear(imaginary, 0, frames);

                // A real periodic signal has mirrored frequency components. A 1/sqrt(f)
                // amplitude gives pink power, with no extra discontinuity at the loop boundary.
                for (int bin = 1; bin < frames / 2; bin++)
                {
                    double phase = random.NextDouble() * 2 * Math.PI;
                    double amplitude = 1 / Math.Sqrt(bin);
                    real[bin] = real[frames - bin] = amplitude * Math.Cos(phase);
                    imaginary[bin] = amplitude * Math.Sin(phase);
                    imaginary[frames - bin] = -imaginary[bin];
                }
                InverseFft(real, imaginary);

                double energy = 0;
                for (int frame = 0; frame < frames; frame++)
                    energy += real[frame] * real[frame];
                double gain = NoiseRms / Math.Sqrt(energy / frames);

                for (int frame = 0; frame < frames; frame++)
                    samples[frame * Channels + channel] = (float)(real[frame] * gain);
            }
            return samples;
        }

        private static void InverseFft(double[] real, double[] imaginary)
        {
            int count = real.Length;
            int reversed = 0;
            for (int i = 1; i < count; i++)
            {
                int bit = count >> 1;
                while ((reversed & bit) != 0)
                {
                    reversed ^= bit;
                    bit >>= 1;
                }
                reversed ^= bit;
                if (i >= reversed)
                    continue;

                double previousReal = real[i];
                double previousImaginary = imaginary[i];
                real[i] = real[reversed];
                imaginary[i] = imaginary[reversed];
                real[reversed] = previousReal;
                imaginary[reversed] = previousImaginary;
            }

            for (int blockSize = 2; blockSize <= count; blockSize <<= 1)
            {
                double angle = 2 * Math.PI / blockSize;
                double stepReal = Math.Cos(angle);
                double stepImaginary = Math.Sin(angle);
                int half = blockSize / 2;
                for (int block = 0; block < count; block += blockSize)
                {
                    double rotationReal = 1;
                    double rotationImaginary = 0;
                    for (int first = block; first < block + half; first++)
                    {
                        int second = first + half;
                        double linkedReal = real[second] * rotationReal - imaginary[second] * rotationImaginary;
                        double linkedImaginary = real[second] * rotationImaginary + imaginary[second] * rotationReal;
                        real[second] = real[first] - linkedReal;
                        imaginary[second] = imaginary[first] - linkedImaginary;
                        real[first] += linkedReal;
                        imaginary[first] += linkedImaginary;

                        double nextReal = rotationReal * stepReal - rotationImaginary * stepImaginary;
                        rotationImaginary = rotationReal * stepImaginary + rotationImaginary * stepReal;
                        rotationReal = nextReal;
                    }
                }
            }

            for (int i = 0; i < count; i++)
                real[i] /= count;
        }
    }
}
