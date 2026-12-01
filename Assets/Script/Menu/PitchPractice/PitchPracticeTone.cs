using System;
using System.IO;
using YARG.Core.Audio;
using YARG.Core.Logging;

namespace YARG.Menu.PitchPractice
{
    /// <summary>
    /// Plays a reference tone for a MIDI pitch through YARG's own audio system. Unity's audio is disabled in this
    /// project (ProjectSettings/AudioManager), so the tone is synthesized into an in-memory WAV and played with
    /// <see cref="GlobalAudioHandler.LoadCustomFile(string, Stream, float, double, bool, SongStem)"/>, the same path
    /// the calibrator uses for its music. No audio assets are added.
    /// </summary>
    public sealed class PitchPracticeTone : IDisposable
    {
        private const int SAMPLE_RATE = 44100;
        private const float AMPLITUDE = 0.3f;
        private const float ATTACK_SECONDS = 0.03f;
        private const float RELEASE_SECONDS = 0.25f;

        // A soft organ-like timbre: mostly the fundamental with a little of the 2nd and 3rd harmonics,
        // which makes the pitch easier to match by ear than a pure sine.
        private static readonly (int Harmonic, float Gain)[] Partials = { (1, 1f), (2, 0.25f), (3, 0.08f) };

        private StemMixer _mixer;

        public void Play(int midiPitch, float seconds)
        {
            Stop();

            try
            {
                var stream = new MemoryStream(CreateWav(midiPitch, seconds));
                _mixer = GlobalAudioHandler.LoadCustomFile("Pitch Practice Tone", stream, 1f, 1.0);
                if (_mixer == null)
                {
                    stream.Dispose();
                    return;
                }

                _mixer.Play();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to play the pitch practice reference tone");
                _mixer = null;
            }
        }

        public void Stop()
        {
            _mixer?.Dispose();
            _mixer = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private static byte[] CreateWav(int midiPitch, float seconds)
        {
            double frequency = 440.0 * Math.Pow(2.0, (midiPitch - 69) / 12.0);
            int sampleCount = (int) (seconds * SAMPLE_RATE);
            int dataBytes = sampleCount * sizeof(short);

            float gainSum = 0f;
            foreach (var (_, gain) in Partials)
            {
                gainSum += gain;
            }

            using var memory = new MemoryStream(44 + dataBytes);
            using var writer = new BinaryWriter(memory);

            // RIFF/WAVE header, 16-bit mono PCM
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + dataBytes);
            writer.Write(new[] { 'W', 'A', 'V', 'E' });
            writer.Write(new[] { 'f', 'm', 't', ' ' });
            writer.Write(16);
            writer.Write((short) 1); // PCM
            writer.Write((short) 1); // mono
            writer.Write(SAMPLE_RATE);
            writer.Write(SAMPLE_RATE * sizeof(short));
            writer.Write((short) sizeof(short));
            writer.Write((short) 16);
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(dataBytes);

            for (int i = 0; i < sampleCount; i++)
            {
                double t = (double) i / SAMPLE_RATE;

                double value = 0.0;
                foreach (var (harmonic, gain) in Partials)
                {
                    value += gain * Math.Sin(2.0 * Math.PI * frequency * harmonic * t);
                }

                // Smooth attack and release so the tone doesn't click
                double envelope = 1.0;
                if (t < ATTACK_SECONDS)
                {
                    envelope = t / ATTACK_SECONDS;
                }

                double remaining = seconds - t;
                if (remaining < RELEASE_SECONDS)
                {
                    envelope = Math.Min(envelope, remaining / RELEASE_SECONDS);
                }

                double sample = value / gainSum * envelope * AMPLITUDE;
                writer.Write((short) Math.Round(sample * short.MaxValue));
            }

            writer.Flush();
            return memory.ToArray();
        }
    }
}
