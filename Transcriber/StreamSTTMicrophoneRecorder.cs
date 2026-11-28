using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SileroVad;
using System;
using System.Net.Security;
using TranscribeCppSharp;
using TranscribeCppSharp.Audio;
using TranscribeCppSharp.Interop;
using static System.Runtime.InteropServices.JavaScript.JSType;


namespace Transcriber
{
    public class StreamSTTMicrophoneRecorder
    {
        public StreamSTTMicrophoneRecorder()
        {
        }

        public StreamSession STTStream;
        public WaveIn waveSource = null;
        //private WaveFileWriter waveFile = null;
        public MemoryStream Stream = new MemoryStream();
        public WaveFormat WaveFormat;
        public string CurrentText;
        public Action TextChanged;
        public VadSegmenter segmenter;
        int vadWindowIndex = 0;
        public bool IsRecording;
        List<VadSpeech> closedSegments;
        public Action StartSegment;
        public Action<VadSpeech> NewSegment;
        public List<float> vadAccum = new List<float>();
        public List<byte> vadAccumBytes = new List<byte>();
        public void StartRecording()
        {
            closedSegments = new List<VadSpeech>();
            vadWindowIndex = 0;
            // Use default microphone (DeviceNumber = 0) and 16 kHz, 16-bit mono format
            waveSource = new WaveIn();
            waveSource.DeviceNumber = 0;
            waveSource.WaveFormat = WaveFormat = new WaveFormat(16000, waveSource.WaveFormat.Channels);
            var options = new VadOptions { MinSilenceDurationMs = 500, Threshold = 0.5f };

            var wsize = SpeechExtractor.Vad.ResolveWindowSize(options, WaveFormat.SampleRate);

            SpeechExtractor.Vad.Start(options with { SampleRate = WaveFormat.SampleRate });

            segmenter = new VadSegmenter(wsize, WaveFormat.SampleRate, options);
            segmenter.StartSegment = () =>
            {
                StartSegment?.Invoke();
            };

            segmenter.NewSegment = (x) =>
            {
                NewSegment?.Invoke(x);
                vadAccum.Clear();
                vadAccumBytes.Clear();
            };

            Stream = new MemoryStream();
            // Hook up the data available event to write data to file
            waveSource.DataAvailable += (sender, e) =>
            {
                Stream.Write(e.Buffer, 0, e.BytesRecorded);
                if (Configs.RuntimeSlicing)
                {
                    RawSourceWaveStream provider = new RawSourceWaveStream(
                                  new MemoryStream(e.Buffer), WaveFormat);
                    ISampleProvider sampleProvider = provider.ToSampleProvider().ToMono();

                    var sampleRate = WaveFormat.SampleRate;

                    var samples = new float[(int)(provider.TotalTime.TotalSeconds * WaveFormat.SampleRate)];
                    var count = 0;
                    int read;

                    while (count < samples.Length && (read = sampleProvider.Read(samples.AsSpan(count))) > 0)                    
                        count += read;
                    
                    var audio = samples[..count];

                    var full = samples.Length / wsize;
                    //total.AddRange(samples);
                    var data = samples.Take(full * wsize).ToArray();
                    vadAccum.AddRange(data);
                    vadAccumBytes.AddRange(e.Buffer);

                    var _probs = SpeechExtractor.Vad.ComputeProbability(data, wsize, sampleRate);

                    samples = samples.Skip(full * wsize).ToArray();

                    for (var i = 0; i < _probs.Length; i++)
                    {
                        segmenter.Append(_probs[i], vadWindowIndex++, closedSegments);
                    }
                }
                else if (Configs.RuntimeTranscribing)
                {
                    MemoryStream ms = new MemoryStream();
                    using (WaveFileWriter writer = new WaveFileWriter(ms, WaveFormat))
                    {
                        writer.Write(e.Buffer, 0, e.Buffer.Length);
                    }

                    var w = WavPcmSourceExt.TryOpen(ms.ToArray());
                    var span = w.ReadWindow(0, (int)w.LengthSamples);
                    STTStream.Feed(span);

                    var newText = STTStream.GetCurrentText().FullText;
                    if (newText != CurrentText)
                    {
                        CurrentText = newText;
                        TextChanged?.Invoke();
                    }
                }

                /*if (waveFile != null)
                {
                    waveFile.Write(e.Buffer, 0, e.BytesRecorded);
                    waveFile.Flush();
                }*/
            };

            // Handle recording stopped event
            waveSource.RecordingStopped += (sender, e) =>
            {
                /*  if (waveFile != null)
                  {
                      waveFile.Dispose();
                      waveFile = null;
                  }*/
                if (waveSource != null)
                {
                    waveSource.Dispose();
                    waveSource = null;
                }
                IsRecording = false;
            };

            // waveFile = new WaveFileWriter(outputFilePath, waveSource.WaveFormat);
            waveSource.StartRecording();
            IsRecording = true;
        }

        public void StopRecording()
        {
            waveSource?.StopRecording();
        }
    }

}