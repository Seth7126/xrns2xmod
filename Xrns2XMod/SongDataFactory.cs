using ICSharpCode.SharpZipLib.Zip;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using Xrns2XMod.Extensions;

namespace Xrns2XMod
{
    public class SongDataFactory
    {
        public event ProgressHandler ReportProgress;

        //public static readonly int[] COMPATIBILITY_SCHEMA_LIST = new int[] { 54, 63, 64 };

        // Invoke the ReportProgress event;
        protected void OnReportProgress(EventReportProgressArgs e)
        {
            if (ReportProgress != null)
                ReportProgress(null, e);
        }


#if RENOISE_4
        private int GetMasterTracksTotalColumns(RenoiseSongTracksSequencerMasterTrack[] sequencerMasterTrack)
        {
            return sequencerMasterTrack[0].NumberOfVisibleEffectColumns;
        }
#else
        private int GetMasterTracksTotalColumns(SequencerMasterTrack[] sequencerMasterTrack)
        {
            return sequencerMasterTrack[0].NumberOfVisibleEffectColumns;
        }
#endif

        public RenoiseSong ExtractRenoiseSong(string filename)
        {
            FileStream fs = new FileStream(filename, FileMode.Open, FileAccess.Read);

            ZipFile zipFile = new ZipFile(fs);

            ZipEntry zipEntry = zipFile.GetEntry("Song.xml");

            StreamReader songStream = new StreamReader(zipFile.GetInputStream(zipEntry));

            XmlSerializer xmlSerializer = new XmlSerializer(typeof(RenoiseSong));

            RenoiseSong renoiseSong;

            try
            {
                renoiseSong = (RenoiseSong)xmlSerializer.Deserialize(songStream);
            }
            catch (Exception e)
            {
                // XML deserialization is all-or-nothing: log the full stack, then abort.
                OnReportProgress(new EventReportProgressArgs(
                    ConversionDiagnostics.FormatError("Song.xml deserialization", e), MsgType.ERROR));

                throw new ConversionException("Song.xml deserialization failed: " + e.Message, e);
            }

            try
            {
                int docVersion = renoiseSong.doc_version;

                //if (Array.BinarySearch(COMPATIBILITY_SCHEMA_LIST, docVersion) < 0)
                //    throw new XrnsException("Song version is not supported by this Xrns2XMod version. Try to save it with a " +
                //            "renoise compatible version (check the homepage for more info)");
            }
            finally
            {
                if (fs != null)
                    fs.Close();

                if (songStream != null)
                    songStream.Close();

                if (zipFile != null)
                    zipFile.Close();
            }

            return renoiseSong;
        }

#if RENOISE_4
        private int GetNumChannels(RenoiseSongTracksSequencerTrack[] sequencerTracks)
#else
        private int GetNumChannels(SequencerTrack[] sequencerTracks)
#endif
        {
            return sequencerTracks.Sum((o) => o.NumberOfVisibleNoteColumns);
        }

#if RENOISE_4
        public SongData ExtractSongData(RenoiseSong renoiseSong, string filename)
        {
            SongData songData = new SongData();

            int masterTracksTotalColumns = GetMasterTracksTotalColumns(renoiseSong.Tracks.SequencerMasterTrack);

            songData.Name = renoiseSong.GlobalSongData.SongName;

            // Renoise 1.x schema has no LinesPerBeat / compatibility flags / engine
            // version: use safe defaults (4 lines per beat, legacy timing model).
            // PlaybackEngineVersion must NOT be 1 (= MOD_VERSION_COMPATIBLE)
            songData.LinesPerBeat = 4;
            songData.SampleOffsetCompatibilityMode = false;
            songData.PitchCompatibilityMode = false;
            songData.PlaybackEngineVersion = 2;

            songData.TicksPerLine = renoiseSong.GlobalSongData.TicksPerLine;
            songData.NumChannels = GetNumChannels(renoiseSong.Tracks.SequencerTrack);
            songData.NumInstruments = renoiseSong.Instruments.Length;
            songData.NumMasterTracksColumns = masterTracksTotalColumns;
            songData.InitialBPM = Convert.ToInt16(renoiseSong.GlobalSongData.BeatsPerMin);
            songData.RestartPosition = renoiseSong.PatternSequence.LoopSelection.CursorPos;
            songData.PatternOrderTable = GetPatternOrderTable(renoiseSong.PatternSequence.PatternSequence);

            songData.Instruments = GetInstrumentsData(renoiseSong.Instruments);
            songData.Patterns = GetPatternData(renoiseSong.PatternPool.Patterns, renoiseSong.Tracks.SequencerTrack, masterTracksTotalColumns);

            LoadFromIni(songData, filename);

            return songData;
        }
#else
        public SongData ExtractSongData(RenoiseSong renoiseSong, string filename)
        {
            SongData songData = new SongData();

            //int[] tracksPositionMap = GenerateChannelsPositionMapAccordingToSubColumns(renoiseSong.Tracks.SequencerTrack);
            int masterTracksTotalColumns = GetMasterTracksTotalColumns(renoiseSong.Tracks.SequencerMasterTrack);

            songData.Name = renoiseSong.GlobalSongData.SongName;
            songData.LinesPerBeat = renoiseSong.GlobalSongData.LinesPerBeat;
            songData.SampleOffsetCompatibilityMode = renoiseSong.GlobalSongData.SampleOffsetCompatibilityMode;
            songData.PitchCompatibilityMode = renoiseSong.GlobalSongData.PitchEffectsCompatibilityMode;
            songData.PlaybackEngineVersion = renoiseSong.GlobalSongData.PlaybackEngineVersion;
            songData.TicksPerLine = renoiseSong.GlobalSongData.TicksPerLine;
            songData.NumChannels = GetNumChannels(renoiseSong.Tracks.SequencerTrack);
            songData.NumInstruments = renoiseSong.Instruments.Instrument.Length;
            songData.NumMasterTracksColumns = masterTracksTotalColumns;
            songData.InitialBPM = Convert.ToInt16(renoiseSong.GlobalSongData.BeatsPerMin);
            songData.LinesPerBeat = renoiseSong.GlobalSongData.LinesPerBeat;
            songData.RestartPosition = renoiseSong.PatternSequence.LoopSelection.CursorPos;
#if RENOISE_15
            // Renoise 1.5 schema only: pattern order is a plain int array
            // (2.1/2.2 still have the new-style SequenceEntries)
            songData.PatternOrderTable = GetPatternOrderTable(renoiseSong.PatternSequence.PatternSequence1);
#else
            songData.PatternOrderTable = GetPatternOrderTable(renoiseSong.PatternSequence.SequenceEntries.SequenceEntry);
#endif

            songData.Instruments = GetInstrumentsData(renoiseSong.Instruments.Instrument);
            songData.Patterns = GetPatternData(renoiseSong.PatternPool.Patterns.Pattern, renoiseSong.Tracks.SequencerTrack, masterTracksTotalColumns);

            LoadFromIni(songData, filename);

            return songData;
        }
#endif

        private static int GetPatternIndex(int columnCount, int row, int column)
        {
            return column + (row * columnCount);
        }
        private static TrackLineData GetPatternCell(IEnumerable<TrackLineData> pattern, int columnCount, int row, int column)
        {
            return pattern.ElementAt(GetPatternIndex(columnCount, row, column));
        }
        private static void SetPatternCell(List<TrackLineData> pattern, int columnCount, int row, int column, TrackLineData val)
        {
            pattern[GetPatternIndex(columnCount, row, column)] = val;
        }

        private void LoadFromIni(SongData songData, string inputFile)
        {
            IniWrapper iniWrapper = new IniWrapper(inputFile, false);

            OnReportProgress(new EventReportProgressArgs(String.Format("Looking on ini path: {0}{1}", Environment.NewLine, iniWrapper.IniPath), MsgType.INFO));

            string message = String.Format("Song configuration {0} found", iniWrapper.IsIniLoad ? String.Empty : "not");

            OnReportProgress(new EventReportProgressArgs(message, MsgType.INFO));

            if (iniWrapper.IsIniLoad)
            {
                for (int ci = 0; ci < songData.NumInstruments; ci++)
                {
                    if (songData.Instruments[ci].Samples == null)
                        continue;

                    for (int si = 0; si < songData.Instruments[ci].Samples.Length; si++)
                    {
                        try
                        {
                            songData.Instruments[ci].Samples[si].DefaultVolume = (byte)iniWrapper.ReadDefaultVolumeSample(ci, si);
                            songData.Instruments[ci].Samples[si].SampleFreq = iniWrapper.ReadFreqSample(ci, si);
                            songData.Instruments[ci].Samples[si].SincInterpolationPoints = (int)iniWrapper.ReadSincInterpolationPoints(ci, si);
                        }
                        catch (Exception e)
                        {
                            OnReportProgress(new EventReportProgressArgs(
                                ConversionDiagnostics.FormatError(String.Format("ini settings, instrument {0}, sample {1}", ci, si), e), MsgType.ERROR));
                        }
                    }
                }
            }
        }

#if RENOISE_4 || RENOISE_15
        // Renoise 1.x / 1.5 schema: the pattern order is a plain int array
        private byte[] GetPatternOrderTable(int[] patternSequence)
        {
            byte[] patternOrder = new byte[patternSequence.Length];

            for (int i = 0; i < patternSequence.Length; i++)
            {
                patternOrder[i] = (byte)patternSequence[i];
            }

            return patternOrder;
        }
#else
        private byte[] GetPatternOrderTable(PatternSequenceEntry[] sequenceEntry)
        {
            byte[] patternSequence = new byte[sequenceEntry.Length];

            for (int i = 0; i < sequenceEntry.Length; i++)
            {
                try
                {
                    patternSequence[i] = (byte)sequenceEntry[i].Pattern;
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("pattern sequence entry {0} parsing", i), e), MsgType.ERROR));
                    patternSequence[i] = 0;
                }
            }

            return patternSequence;
        }
#endif

#if RENOISE_4
        // Renoise 1.x schema: element-nested class names (RenoiseSong*), flat containers,
        // one LoopMode enum type per envelope kind, no per-sample Transpose
        private InstrumentData[] GetInstrumentsData(RenoiseSongInstrument[] renoiseInstruments)
        {
            InstrumentData[] instrumentsData = new InstrumentData[renoiseInstruments.Length];

            for (int ci = 0; ci < instrumentsData.Length; ci++)
            {
                try
                {
                    instrumentsData[ci].Name = Utility.NullToString(renoiseInstruments[ci].Name);

                    RenoiseSongInstrumentEnvelopes envelopes = renoiseInstruments[ci].Envelopes;

                    if (envelopes != null)
                    {
                        RenoiseSongInstrumentEnvelopesVolume vol = envelopes.Volume;
                        if (vol != null)
                        {
                            instrumentsData[ci].VolumeEnabled = vol.IsActive;
                            if (vol.Nodes != null && vol.Nodes.Points != null)
                                instrumentsData[ci].EnvVolumePoints = vol.Nodes.Points;
                            instrumentsData[ci].VolumeFadeOut = vol.Decay;
                            instrumentsData[ci].VolumeSustainEnabled = vol.SustainIsActive;
                            instrumentsData[ci].VolumeSustainPoint = vol.SustainPos;
                            instrumentsData[ci].VolumeLoopEnabled = vol.LoopMode.ToString() != "Off";
                            instrumentsData[ci].VolumeLoopStart = vol.LoopStart;
                            instrumentsData[ci].VolumeLoopEnd = vol.LoopEnd;
                        }

                        RenoiseSongInstrumentEnvelopesPan pan = envelopes.Pan;
                        if (pan != null)
                        {
                            instrumentsData[ci].PanningEnabled = pan.IsActive;
                            if (pan.Nodes != null && pan.Nodes.Points != null)
                                instrumentsData[ci].EnvPanningPoints = pan.Nodes.Points;
                            instrumentsData[ci].PanningSustainEnabled = pan.SustainIsActive;
                            instrumentsData[ci].PanningSustainPoint = pan.SustainPos;
                            instrumentsData[ci].PanningLoopEnabled = pan.LoopMode.ToString() != "Off";
                            instrumentsData[ci].PanningLoopStart = pan.LoopStart;
                            instrumentsData[ci].PanningLoopEnd = pan.LoopEnd;
                        }
                    }

                    // keymap - old schema: plain int array, one entry per note
                    instrumentsData[ci].KeyMap = new int[120];

                    int[] splitMap = renoiseInstruments[ci].SplitMap;

                    if (splitMap != null)
                    {
                        for (int i = 0; i < splitMap.Length && i < 120; i++)
                            instrumentsData[ci].KeyMap[i] = splitMap[i];
                    }

                    if (renoiseInstruments[ci].Samples != null)
                        instrumentsData[ci].Samples = GetSamplesData(ci, renoiseInstruments[ci].Samples);
                    else
                        instrumentsData[ci].Samples = new SampleData[0];
                }
                catch (Exception e)
                {
                    // per-instrument fault tolerance: log and keep a safe, empty instrument
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0} ('{1}') parsing", ci, Utility.NullToString(renoiseInstruments[ci].Name)), e), MsgType.ERROR));

                    InstrumentData fallback = new InstrumentData();
                    fallback.Name = Utility.NullToString(renoiseInstruments[ci].Name);
                    fallback.KeyMap = new int[120];
                    fallback.Samples = new SampleData[0];
                    instrumentsData[ci] = fallback;
                }
            }

            return instrumentsData;
        }

        private SampleData[] GetSamplesData(int instrumentIndex, RenoiseSongInstrumentSample[] renoiseSamples)
        {
            const int DefaultSampleVolume = 64;
            const int DefaultSincInterpolationPoints = 2; //BASS uses this as default

            SampleData[] samples = new SampleData[renoiseSamples.Length];

            for (int si = 0; si < samples.Length; si++)
            {
                try
                {
                    samples[si].Name = renoiseSamples[si].Name;
                    samples[si].Volume = Math.Abs(renoiseSamples[si].Volume);
                    samples[si].LoopStart = renoiseSamples[si].LoopStart;
                    samples[si].LoopEnd = renoiseSamples[si].LoopEnd;
                    samples[si].Panning = renoiseSamples[si].Panning;
                    samples[si].FineTune = renoiseSamples[si].Finetune;
                    samples[si].LoopMode = renoiseSamples[si].LoopMode.ToString();
                    // 1.x schema has no per-sample Transpose
                    samples[si].Transpose = 0;
                    samples[si].RelNoteNumber = renoiseSamples[si].BaseNote;
                    samples[si].DefaultVolume = DefaultSampleVolume;
                    samples[si].SincInterpolationPoints = DefaultSincInterpolationPoints;
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0}, sample {1} parsing", instrumentIndex, si), e), MsgType.ERROR));
                }
            }

            return samples;
        }
#elif RENOISE_OLD
        // Renoise 1.5 / 2.1 / 2.2 schema:
        // - envelopes: RenoiseInstrument.Envelopes (InstrumentEnvelopes)
        // - keymap:    RenoiseInstrument.SplitMap (int[120], one entry per note)
        // - InstrumentSample has no Transpose
        private InstrumentData[] GetInstrumentsData(RenoiseInstrument[] renoiseInstruments)
        {
            InstrumentData[] instrumentsData = new InstrumentData[renoiseInstruments.Length];

            for (int ci = 0; ci < instrumentsData.Length; ci++)
            {
                try
                {
                    instrumentsData[ci].Name = Utility.NullToString(renoiseInstruments[ci].Name);

                    InstrumentEnvelopes envelopes = renoiseInstruments[ci].Envelopes;

                    if (envelopes != null)
                    {
                        InstrumentPlayerEnvelope vol = envelopes.Volume;
                        if (vol != null)
                        {
                            instrumentsData[ci].VolumeEnabled = vol.IsActive;
                            if (vol.Nodes != null && vol.Nodes.Points != null)
                                instrumentsData[ci].EnvVolumePoints = vol.Nodes.Points;
                            instrumentsData[ci].VolumeFadeOut = vol.Decay;
                            instrumentsData[ci].VolumeSustainEnabled = vol.SustainIsActive;
                            instrumentsData[ci].VolumeSustainPoint = vol.SustainPos;
                            instrumentsData[ci].VolumeLoopEnabled = vol.LoopMode != InstrumentPlayerEnvelopeLoopMode.Off;
                            instrumentsData[ci].VolumeLoopStart = vol.LoopStart;
                            instrumentsData[ci].VolumeLoopEnd = vol.LoopEnd;
                        }

                        InstrumentPlayerEnvelope pan = envelopes.Pan;
                        if (pan != null)
                        {
                            instrumentsData[ci].PanningEnabled = pan.IsActive;
                            if (pan.Nodes != null && pan.Nodes.Points != null)
                                instrumentsData[ci].EnvPanningPoints = pan.Nodes.Points;
                            instrumentsData[ci].PanningSustainEnabled = pan.SustainIsActive;
                            instrumentsData[ci].PanningSustainPoint = pan.SustainPos;
                            instrumentsData[ci].PanningLoopEnabled = pan.LoopMode != InstrumentPlayerEnvelopeLoopMode.Off;
                            instrumentsData[ci].PanningLoopStart = pan.LoopStart;
                            instrumentsData[ci].PanningLoopEnd = pan.LoopEnd;
                        }
                    }

                    // keymap - old schema: plain int array, one entry per note
                    instrumentsData[ci].KeyMap = new int[120];

                    int[] splitMap = renoiseInstruments[ci].SplitMap;

                    if (splitMap != null)
                    {
                        for (int i = 0; i < splitMap.Length && i < 120; i++)
                            instrumentsData[ci].KeyMap[i] = splitMap[i];
                    }

                    bool sampleExists = renoiseInstruments[ci].Samples != null
                        && renoiseInstruments[ci].Samples.Sample != null;

                    if (sampleExists)
                        instrumentsData[ci].Samples = GetSamplesData(ci, renoiseInstruments[ci].Samples.Sample);
                    else
                        instrumentsData[ci].Samples = new SampleData[0];
                }
                catch (Exception e)
                {
                    // per-instrument fault tolerance: log and keep a safe, empty instrument
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0} ('{1}') parsing", ci, Utility.NullToString(renoiseInstruments[ci].Name)), e), MsgType.ERROR));

                    InstrumentData fallback = new InstrumentData();
                    fallback.Name = Utility.NullToString(renoiseInstruments[ci].Name);
                    fallback.KeyMap = new int[120];
                    fallback.Samples = new SampleData[0];
                    instrumentsData[ci] = fallback;
                }
            }

            return instrumentsData;
        }

        private SampleData[] GetSamplesData(int instrumentIndex, InstrumentSample[] renoiseSamples)
        {
            const int DefaultSampleVolume = 64;
            const int DefaultSincInterpolationPoints = 2; //BASS uses this as default

            SampleData[] samples = new SampleData[renoiseSamples.Length];

            for (int si = 0; si < samples.Length; si++)
            {
                try
                {
                    samples[si].Name = renoiseSamples[si].Name;
                    samples[si].Volume = Math.Abs(renoiseSamples[si].Volume);
                    samples[si].LoopStart = renoiseSamples[si].LoopStart;
                    samples[si].LoopEnd = renoiseSamples[si].LoopEnd;
                    samples[si].Panning = renoiseSamples[si].Panning;
                    samples[si].FineTune = renoiseSamples[si].Finetune;
                    samples[si].LoopMode = renoiseSamples[si].LoopMode.ToString();
                    // old schema has no per-sample Transpose
                    samples[si].Transpose = 0;
                    samples[si].RelNoteNumber = renoiseSamples[si].BaseNote;
                    samples[si].DefaultVolume = DefaultSampleVolume;
                    samples[si].SincInterpolationPoints = DefaultSincInterpolationPoints;
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0}, sample {1} parsing", instrumentIndex, si), e), MsgType.ERROR));
                }
            }

            return samples;
        }
#elif RENOISE_37
        private InstrumentData[] GetInstrumentsData(RenoiseInstrument[] renoiseInstruments)
        {
            InstrumentData[] instrumentsData = new InstrumentData[renoiseInstruments.Length];

            for (int ci = 0; ci < instrumentsData.Length; ci++)
            {
                try
                {
                    instrumentsData[ci].Name = Utility.NullToString(renoiseInstruments[ci].Name);

                    InstrumentSampleEnvelopes envelopes = renoiseInstruments[ci].SampleEnvelopes;

                    if (envelopes != null)
                    {
                        InstrumentPlayerEnvelope vol = envelopes.Volume;
                        if (vol != null)
                        {
                            instrumentsData[ci].VolumeEnabled = vol.IsActive;
                            if (vol.Nodes != null && vol.Nodes.Points != null)
                                instrumentsData[ci].EnvVolumePoints = vol.Nodes.Points;
                            instrumentsData[ci].VolumeFadeOut = vol.Decay;
                            instrumentsData[ci].VolumeSustainEnabled = vol.SustainIsActive;
                            instrumentsData[ci].VolumeSustainPoint = vol.SustainPos;
                            instrumentsData[ci].VolumeLoopEnabled = vol.LoopMode != InstrumentPlayerEnvelopeLoopMode.Off;
                            instrumentsData[ci].VolumeLoopStart = vol.LoopStart;
                            instrumentsData[ci].VolumeLoopEnd = vol.LoopEnd;
                        }

                        InstrumentPlayerEnvelope pan = envelopes.Pan;
                        if (pan != null)
                        {
                            instrumentsData[ci].PanningEnabled = pan.IsActive;
                            if (pan.Nodes != null && pan.Nodes.Points != null)
                                instrumentsData[ci].EnvPanningPoints = pan.Nodes.Points;
                            instrumentsData[ci].PanningSustainEnabled = pan.SustainIsActive;
                            instrumentsData[ci].PanningSustainPoint = pan.SustainPos;
                            instrumentsData[ci].PanningLoopEnabled = pan.LoopMode != InstrumentPlayerEnvelopeLoopMode.Off;
                            instrumentsData[ci].PanningLoopStart = pan.LoopStart;
                            instrumentsData[ci].PanningLoopEnd = pan.LoopEnd;
                        }
                    }

                    // keymap - only noteOn are taken
                    instrumentsData[ci].KeyMap = new int[120];

                    bool sampleExists = renoiseInstruments[ci].Samples != null
                        && renoiseInstruments[ci].Samples.Sample != null;

                    if (sampleExists)
                    {
                        SampleSplitMapping[] noteOnMappings =
                            (renoiseInstruments[ci].SampleSplitMap != null
                             && renoiseInstruments[ci].SampleSplitMap.NoteOnMappings != null)
                            ? renoiseInstruments[ci].SampleSplitMap.NoteOnMappings.NoteOnMapping
                            : null;

                        if (noteOnMappings != null)
                        {
                            foreach (SampleSplitMapping mapping in noteOnMappings)
                            {
                                int noteStart = Math.Max(0, mapping.NoteStart);
                                int noteEnd = Math.Min(mapping.NoteEnd, 119);
                                for (int i = noteStart; i <= noteEnd; i++)
                                    instrumentsData[ci].KeyMap[i] = mapping.SampleIndex;
                            }
                        }

                        instrumentsData[ci].Samples = GetSamplesData(ci, renoiseInstruments[ci].Samples.Sample, noteOnMappings);
                    }
                    else
                    {
                        instrumentsData[ci].Samples = new SampleData[0];
                    }
                }
                catch (Exception e)
                {
                    // per-instrument fault tolerance: log and keep a safe, empty instrument
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0} ('{1}') parsing", ci, Utility.NullToString(renoiseInstruments[ci].Name)), e), MsgType.ERROR));

                    InstrumentData fallback = new InstrumentData();
                    fallback.Name = Utility.NullToString(renoiseInstruments[ci].Name);
                    fallback.KeyMap = new int[120];
                    fallback.Samples = new SampleData[0];
                    instrumentsData[ci] = fallback;
                }
            }

            return instrumentsData;
        }

        private SampleData[] GetSamplesData(int instrumentIndex, InstrumentSample[] renoiseSamples, SampleSplitMapping[] noteOnMappings)
        {
            const int DefaultSampleVolume = 64;
            const int DefaultSincInterpolationPoints = 2; //BASS uses this as default

            SampleData[] samples = new SampleData[renoiseSamples.Length];

            for (int si = 0; si < samples.Length; si++)
            {
                try
                {
                    samples[si].Name = renoiseSamples[si].Name;
                    samples[si].Volume = Math.Abs(renoiseSamples[si].Volume);
                    samples[si].LoopStart = renoiseSamples[si].LoopStart;
                    samples[si].LoopEnd = renoiseSamples[si].LoopEnd;
                    samples[si].Panning = renoiseSamples[si].Panning;
                    samples[si].FineTune = renoiseSamples[si].Finetune;
                    samples[si].LoopMode = renoiseSamples[si].LoopMode.ToString();
                    samples[si].Transpose = renoiseSamples[si].Transpose;
                    samples[si].RelNoteNumber = renoiseSamples[si].BaseNote;
                    samples[si].DefaultVolume = DefaultSampleVolume;
                    samples[si].SincInterpolationPoints = DefaultSincInterpolationPoints;
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0}, sample {1} parsing", instrumentIndex, si), e), MsgType.ERROR));
                }
            }

            // SampleSplitMapping might be not of the same length of InstrumentSample
            if (noteOnMappings != null)
            {
                bool warningKeyMapFound = false;

                foreach (SampleSplitMapping mapping in noteOnMappings)
                {
                    int sampleIndex = mapping.SampleIndex;
                    if (sampleIndex < 0 || sampleIndex >= samples.Length)
                        continue;

                    if (samples[sampleIndex].RelNoteNumber == 0)
                        samples[sampleIndex].RelNoteNumber = (sbyte)mapping.BaseNote;
                    else if (mapping.BaseNote != samples[sampleIndex].RelNoteNumber)
                        warningKeyMapFound = true;
                }

                if (warningKeyMapFound)
                    OnReportProgress(new EventReportProgressArgs("Found Keymaps with same samples and different basenote", MsgType.WARNING));
            }

            return samples;
        }
#else
        private InstrumentData[] GetInstrumentsData(RenoiseInstrument[] renoiseInstruments)
        {
            InstrumentData[] instrumentsData = new InstrumentData[renoiseInstruments.Length];

            for (int ci = 0; ci < instrumentsData.Length; ci++)
            {
                try
                {
                    instrumentsData[ci].Name = Utility.NullToString(renoiseInstruments[ci].Name);

                    SampleModulationSet sms = renoiseInstruments[ci].SampleGenerator.ModulationSets.ModulationSet[0];

                    if (sms.Devices != null)
                    {
                        if (sms.Devices.SampleCompatibilityModulationDevice != null)
                        {
                            foreach (SampleCompatibilityModulationDevice scmd in sms.Devices.SampleCompatibilityModulationDevice)
                            {
                                switch (scmd.Target)
                                {
                                    case SampleCompatibilityModulationDeviceTarget.Volume:
                                        // volume

                                        instrumentsData[ci].VolumeEnabled = Convert.ToBoolean(scmd.IsActive.Value);
                                        instrumentsData[ci].EnvVolumePoints = scmd.EnvelopeNodes.Points;
                                        instrumentsData[ci].VolumeFadeOut = (int)scmd.EnvelopeDecay.Value;

                                        instrumentsData[ci].VolumeSustainEnabled = scmd.EnvelopeSustainIsActive;

                                        instrumentsData[ci].VolumeSustainPoint = scmd.EnvelopeSustainPos;

                                        instrumentsData[ci].VolumeLoopEnabled = scmd.EnvelopeLoopMode != SampleCompatibilityModulationDeviceEnvelopeLoopMode.Off;

                                        instrumentsData[ci].VolumeLoopStart = scmd.EnvelopeLoopStart;
                                        instrumentsData[ci].VolumeLoopEnd = scmd.EnvelopeLoopEnd;

                                        break;
                                    case SampleCompatibilityModulationDeviceTarget.Panning:

                                        //panning
                                        instrumentsData[ci].PanningEnabled = Convert.ToBoolean(scmd.IsActive.Value);

                                        instrumentsData[ci].EnvPanningPoints = scmd.EnvelopeNodes.Points;
                                        instrumentsData[ci].PanningLoopStart = scmd.EnvelopeLoopStart;
                                        instrumentsData[ci].PanningLoopEnd = scmd.EnvelopeLoopEnd;

                                        instrumentsData[ci].PanningSustainEnabled = scmd.EnvelopeSustainIsActive;

                                        instrumentsData[ci].PanningSustainPoint = scmd.EnvelopeSustainPos;

                                        instrumentsData[ci].PanningLoopEnabled = scmd.EnvelopeLoopMode != SampleCompatibilityModulationDeviceEnvelopeLoopMode.Off;

                                        break;
                                }
                            }
                        }
                        else if (sms.Devices.SampleEnvelopeModulationDevice != null)
                        {
                            const double DeltaValue = 10.665;

                            foreach (SampleEnvelopeModulationDevice semd in sms.Devices.SampleEnvelopeModulationDevice)
                            {
                                switch (semd.Target)
                                {
                                    case SampleEnvelopeModulationDeviceTarget.Volume:
                                        // volume

                                        instrumentsData[ci].VolumeEnabled = Convert.ToBoolean(semd.IsActive.Value);

                                        if (semd.Nodes.Points != null)
                                            instrumentsData[ci].EnvVolumePoints = semd.Nodes.Points.Select((x) => ((int)Math.Round(Int32.Parse(x.Split(',')[0]) / DeltaValue)).ToString() + ',' + x.Split(',')[1]).ToArray<string>();

                                        instrumentsData[ci].VolumeSustainEnabled = semd.SustainIsActive;
                                        instrumentsData[ci].VolumeSustainPoint = (int)(semd.SustainPos / DeltaValue);
                                        instrumentsData[ci].VolumeLoopEnabled = semd.LoopMode != SampleEnvelopeModulationDeviceLoopMode.Off;
                                        instrumentsData[ci].VolumeLoopStart = (int)(semd.LoopStart / DeltaValue);
                                        instrumentsData[ci].VolumeLoopEnd = (int)(semd.LoopEnd / DeltaValue);

                                        instrumentsData[ci].VolumeFadeOut = (int)semd.Decay.Value;

                                        break;
                                    case SampleEnvelopeModulationDeviceTarget.Panning:

                                        //panning
                                        instrumentsData[ci].PanningEnabled = Convert.ToBoolean(semd.IsActive.Value);

                                        if (semd.Nodes.Points != null)
                                            instrumentsData[ci].EnvPanningPoints = semd.Nodes.Points.Select((x) => ((int)Math.Round(Int32.Parse(x.Split(',')[0]) / DeltaValue)).ToString() + ',' + x.Split(',')[1]).ToArray<string>();

                                        instrumentsData[ci].PanningSustainEnabled = semd.SustainIsActive;
                                        instrumentsData[ci].PanningSustainPoint = (int)(semd.SustainPos / DeltaValue);
                                        instrumentsData[ci].PanningLoopEnabled = semd.LoopMode != SampleEnvelopeModulationDeviceLoopMode.Off;
                                        instrumentsData[ci].PanningLoopStart = (int)(semd.LoopStart / DeltaValue);
                                        instrumentsData[ci].PanningLoopEnd = (int)(semd.LoopEnd / DeltaValue);

                                        break;
                                }
                            }
                        }
                    }

                    // keymap - only noteOn are taken
                    instrumentsData[ci].KeyMap = new int[120];
                    int sampleIndex = 0;

                    bool sampleExists = renoiseInstruments[ci].SampleGenerator.Samples != null;

                    if (sampleExists)
                    {
                        // keymap
                        foreach (Sample noteMap in renoiseInstruments[ci].SampleGenerator.Samples.Sample)
                        {
                            int noteStart = Math.Max(0, noteMap.Mapping.NoteStart);
                            int noteEnd = Math.Min(noteMap.Mapping.NoteEnd, 119);
                            for (int i = noteStart; i <= noteEnd; i++)
                                instrumentsData[ci].KeyMap[i] = sampleIndex;
                            sampleIndex++;
                        }

                        instrumentsData[ci].Samples = GetSamplesData(ci, renoiseInstruments[ci].SampleGenerator.Samples.Sample);
                    }
                    else
                    {
                        // if instrument has no sample, create an empty array
                        instrumentsData[ci].Samples = new SampleData[0];
                    }
                }
                catch (Exception e)
                {
                    // per-instrument fault tolerance: log and keep a safe, empty instrument
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0} ('{1}') parsing", ci, Utility.NullToString(renoiseInstruments[ci].Name)), e), MsgType.ERROR));

                    InstrumentData fallback = new InstrumentData();
                    fallback.Name = Utility.NullToString(renoiseInstruments[ci].Name);
                    fallback.KeyMap = new int[120];
                    fallback.Samples = new SampleData[0];
                    instrumentsData[ci] = fallback;
                }
            }

            return instrumentsData;
        }

        private SampleData[] GetSamplesData(int instrumentIndex, Sample[] renoiseSamples)
        {
            const int DefaultSampleVolume = 64;
            const int DefaultSincInterpolationPoints = 2; //BASS uses this as default

            SampleData[] samples = new SampleData[renoiseSamples.Length];

            for (int si = 0; si < samples.Length; si++)
            {
                try
                {
                    samples[si].Name = renoiseSamples[si].Name;
                    samples[si].Volume = Math.Abs(renoiseSamples[si].Volume);
                    samples[si].LoopStart = renoiseSamples[si].LoopStart;
                    samples[si].LoopEnd = renoiseSamples[si].LoopEnd;
                    samples[si].Panning = renoiseSamples[si].Panning;
                    samples[si].FineTune = renoiseSamples[si].Finetune;
                    samples[si].LoopMode = renoiseSamples[si].LoopMode.ToString();
                    samples[si].Transpose = renoiseSamples[si].Transpose;
                    samples[si].RelNoteNumber = (sbyte)renoiseSamples[si].Mapping.BaseNote;
                    samples[si].DefaultVolume = DefaultSampleVolume;
                    samples[si].SincInterpolationPoints = DefaultSincInterpolationPoints;
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("instrument {0}, sample {1} parsing", instrumentIndex, si), e), MsgType.ERROR));
                }
            }

            return samples;
        }
#endif

        // ---- helpers shared by every schema branch ----
        // Renoise 3.0+
        private string ConvertNullEffectToZero(string value)
        {
            return value ?? "00";
        }
        private static string NullIfEmpty(string value)
        {
            if (string.IsNullOrEmpty(value) || value == ".." || value == "---")
                return null;
            return value;
        }

#if RENOISE_4
        // -------------------------------------------------------------------
        // Renoise 1.x schema: all pattern-related classes are element-named
        // (RenoiseSongPatternPoolPattern, RenoiseSongTracksSequencerTrack, ...)
        // and NoteColumns / EffectColumns are DIRECT arrays (no container
        // element, no .NoteColumn / .EffectColumn property). There is no
        // Delay column in 1.x.
        // -------------------------------------------------------------------
        private PatternData[] GetPatternData(RenoiseSongPatternPoolPattern[] renoisePatterns, RenoiseSongTracksSequencerTrack[] sequencerTracks, int numMasterTrackColumns)
        {
            PatternData[] patternsData = new PatternData[renoisePatterns.Length];

            int numChannels = GetNumChannels(sequencerTracks);

            for (int cp = 0; cp < renoisePatterns.Length; cp++)
            {
                try
                {
                    TrackLineData[] tracksLineData = GetLineTrackDataFromPattern(renoisePatterns[cp], sequencerTracks, cp);

                    MasterTrackLineData[] masterTracksLineData = GetMasterTrackDataFromPattern(renoisePatterns[cp], cp, numMasterTrackColumns);

                    patternsData[cp].TracksLineData = tracksLineData;

                    patternsData[cp].MasterTrackLineData = masterTracksLineData;

                    patternsData[cp].NumRows = renoisePatterns[cp].NumberOfLines;
                }
                catch (Exception e)
                {
                    // per-pattern fault tolerance: log and keep a full-size, empty pattern
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("pattern {0} parsing", cp), e), MsgType.ERROR));

                    int numRows;
                    try { numRows = renoisePatterns[cp].NumberOfLines; }
                    catch { numRows = 64; }

                    patternsData[cp].NumRows = numRows;
                    patternsData[cp].TracksLineData = new TrackLineData[numRows * numChannels];
                    patternsData[cp].MasterTrackLineData = new MasterTrackLineData[numRows * numMasterTrackColumns];
                }
            }

            return patternsData;
        }

        private MasterTrackLineData[] GetMasterTrackDataFromPattern(RenoiseSongPatternPoolPattern renoisePattern, int patternIndex, int numColumns)
        {
            int numRows = renoisePattern.NumberOfLines;
            int totalMasterTracksData = numRows * numColumns;

            MasterTrackLineData[] masterTrackStructsData = new MasterTrackLineData[totalMasterTracksData];

            if (renoisePattern.Tracks.PatternMasterTrack[0].Lines != null)
            {
                for (int cl = 0; cl < renoisePattern.Tracks.PatternMasterTrack[0].Lines.Length; cl++)
                {
                    try
                    {
                        var masterLine = renoisePattern.Tracks.PatternMasterTrack[0].Lines[cl];

                        // 1.x: EffectColumns is a DIRECT array
                        if (masterLine.EffectColumns == null)
                            continue;

                        int row = masterLine.index;

                        if (row >= numRows) continue;

                        for (int cc = 0; cc < masterLine.EffectColumns.Length; cc++)
                        {
                            string effectnumber = masterLine.EffectColumns[cc].Number;
                            string effectvalue = masterLine.EffectColumns[cc].Value;

                            if ((effectnumber == null && effectvalue == null) == false)
                            {
                                int posInPattern = (numColumns * row) + cc;

                                masterTrackStructsData[posInPattern].IsSet = true;

                                masterTrackStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                masterTrackStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        OnReportProgress(new EventReportProgressArgs(
                            ConversionDiagnostics.FormatError(String.Format("pattern {0}, master track line {1} parsing", patternIndex, cl), e), MsgType.ERROR));
                    }
                }
            }

            return masterTrackStructsData;
        }

        private TrackLineData[] GetLineTrackDataFromPattern(RenoiseSongPatternPoolPattern renoisePattern, RenoiseSongTracksSequencerTrack[] sequencerTracks, int patternIndex)
        {
            int numRows = renoisePattern.NumberOfLines;
            int numChannels = GetNumChannels(sequencerTracks);
            int patternDataSize = numRows * numChannels;

            TrackLineData[] patternStructsData = new TrackLineData[patternDataSize];

            int channelIndex = 0;

            foreach (var patternTrackIterator in renoisePattern.Tracks.PatternTrack.WithIndex())
            {
                int track = patternTrackIterator.Index;
                var patternTrack = patternTrackIterator.Value;
                int numVisibleColumnsTrack = sequencerTracks[track].NumberOfVisibleNoteColumns;
                int maxVisibleColumnIndex = numVisibleColumnsTrack - 1;

                if (patternTrack.Lines != null)
                {
                    foreach (var line in patternTrack.Lines)
                    {
                        int row = line.index;

                        if (row >= numRows)
                            continue;

                        // note columns section (1.x: direct array, no Delay column)
                        if (line.NoteColumns != null)
                        {
                            foreach (var noteColumnIterator in line.NoteColumns.WithIndex())
                            {
                                int column = noteColumnIterator.Index;

                                if (column > maxVisibleColumnIndex)
                                    continue;

                                try
                                {
                                    var noteColumn = noteColumnIterator.Value;

                                    string note = NullIfEmpty(noteColumn.Note);
                                    string instrument = NullIfEmpty(noteColumn.Instrument);
                                    string volume = NullIfEmpty(noteColumn.Volume);
                                    string panning = NullIfEmpty(noteColumn.Panning);

                                    int trackAssigned = channelIndex + column;
                                    int posInPattern = (row * numChannels) + trackAssigned;

                                    if (note != null || instrument != null || volume != null || panning != null)
                                    {
                                        patternStructsData[posInPattern].IsSet = true;

                                        patternStructsData[posInPattern].Track = trackAssigned;
                                        patternStructsData[posInPattern].Row = row;
                                        patternStructsData[posInPattern].Note = note;
                                        patternStructsData[posInPattern].Instrument = instrument;
                                        patternStructsData[posInPattern].Volume = volume;
                                        patternStructsData[posInPattern].Panning = panning;
                                        patternStructsData[posInPattern].Delay = null;

                                        System.Diagnostics.Debug.WriteLine(String.Format(
                                            "row: {0} column: {1} track: {2} note: {3} volume {4} panning {5}",
                                                row, column, track, note, volume, panning)
                                        );
                                    }
                                }
                                catch (Exception e)
                                {
                                    OnReportProgress(new EventReportProgressArgs(
                                        ConversionDiagnostics.FormatError(String.Format("pattern {0}, row {1}, track {2}, note column {3} parsing", patternIndex, row, track, column), e), MsgType.ERROR));
                                }
                            }
                        }

                        // effect columns section (1.x: direct array)
                        if (line.EffectColumns != null)
                        {
                            foreach (var effectColumnIterator in line.EffectColumns.WithIndex())
                            {
                                int column = effectColumnIterator.Index;

                                if (column > 0 || column > maxVisibleColumnIndex)
                                    continue;

                                try
                                {
                                    var effectColumn = effectColumnIterator.Value;

                                    string effectnumber = NullIfEmpty(effectColumn.Number);
                                    string effectvalue = NullIfEmpty(effectColumn.Value);

                                    int trackAssigned = channelIndex;

                                    if (effectnumber != null || effectvalue != null)
                                    {
                                        for (int iCol = 0; iCol < numVisibleColumnsTrack; iCol++)
                                        {
                                            int posInPattern = (row * numChannels) + trackAssigned + iCol;

                                            patternStructsData[posInPattern].IsSet = true;

                                            patternStructsData[posInPattern].Track = trackAssigned;
                                            patternStructsData[posInPattern].Row = row;
                                            patternStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                            patternStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);

                                            System.Diagnostics.Debug.WriteLine(String.Format(
                                                "row: {0} column: {1} track: {2} effect: {3} value: {4}", row, iCol, track, effectnumber, effectvalue)
                                            );
                                        }
                                    }
                                }
                                catch (Exception e)
                                {
                                    OnReportProgress(new EventReportProgressArgs(
                                        ConversionDiagnostics.FormatError(String.Format("pattern {0}, row {1}, track {2}, effect column {3} parsing", patternIndex, row, track, column), e), MsgType.ERROR));
                                }
                            }
                        }
                    }
                }

                channelIndex += sequencerTracks[track].NumberOfVisibleNoteColumns;
            }

            return patternStructsData;
        }
#else
        private PatternData[] GetPatternData(Pattern[] renoisePatterns, SequencerTrack[] sequencerTracks, int numMasterTrackColumns)
        {
            PatternData[] patternsData = new PatternData[renoisePatterns.Length];

            int numChannels = GetNumChannels(sequencerTracks);

            for (int cp = 0; cp < renoisePatterns.Length; cp++)
            {
                try
                {
                    TrackLineData[] tracksLineData = GetLineTrackDataFromPattern(renoisePatterns[cp], sequencerTracks, cp);

                    MasterTrackLineData[] masterTracksLineData = GetMasterTrackDataFromPattern(renoisePatterns[cp], cp, numMasterTrackColumns);

                    patternsData[cp].TracksLineData = tracksLineData;

                    patternsData[cp].MasterTrackLineData = masterTracksLineData;

                    patternsData[cp].NumRows = renoisePatterns[cp].NumberOfLines;
                }
                catch (Exception e)
                {
                    // per-pattern fault tolerance: log and keep a full-size, empty pattern
                    // (converters index TracksLineData by NumRows * numChannels, so the
                    //  fallback must have the expected size)
                    OnReportProgress(new EventReportProgressArgs(
                        ConversionDiagnostics.FormatError(String.Format("pattern {0} parsing", cp), e), MsgType.ERROR));

                    int numRows;
                    try { numRows = renoisePatterns[cp].NumberOfLines; }
                    catch { numRows = 64; }

                    patternsData[cp].NumRows = numRows;
                    patternsData[cp].TracksLineData = new TrackLineData[numRows * numChannels];
                    patternsData[cp].MasterTrackLineData = new MasterTrackLineData[numRows * numMasterTrackColumns];
                }
            }

            return patternsData;

        }

        private MasterTrackLineData[] GetMasterTrackDataFromPattern(Pattern renoisePattern, int patternIndex, int numColumns)
        {
            int numRows = renoisePattern.NumberOfLines;
            int totalMasterTracksData = numRows * numColumns;

            MasterTrackLineData[] masterTrackStructsData = new MasterTrackLineData[totalMasterTracksData];

            if (renoisePattern.Tracks.PatternMasterTrack[0].Lines != null)
            {
                for (int cl = 0; cl < renoisePattern.Tracks.PatternMasterTrack[0].Lines.Length; cl++)
                {
                    try
                    {
                        var masterLine = renoisePattern.Tracks.PatternMasterTrack[0].Lines[cl];

                        if (masterLine.EffectColumns == null || masterLine.EffectColumns.EffectColumn == null)
                            continue;

                        // row index starts from 0
                        int row = masterLine.index;

                        if (row >= numRows) continue;

                        for (int cc = 0; cc < masterLine.EffectColumns.EffectColumn.Length; cc++)
                        {
                            string effectnumber = null;
                            string effectvalue = null;

                            effectnumber = masterLine.EffectColumns.EffectColumn[cc].Number;
                            effectvalue = masterLine.EffectColumns.EffectColumn[cc].Value;

                            if ((effectnumber == null && effectvalue == null) == false)
                            {
                                int posInPattern = (numColumns * row) + cc;

                                masterTrackStructsData[posInPattern].IsSet = true;

                                masterTrackStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                masterTrackStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        OnReportProgress(new EventReportProgressArgs(
                            ConversionDiagnostics.FormatError(String.Format("pattern {0}, master track line {1} parsing", patternIndex, cl), e), MsgType.ERROR));
                    }
                }
            }

            return masterTrackStructsData;
        }

        /*
         *  Store all the row/track data in an array with size = (pattern.rows * numChannels)
         * */
        private TrackLineData[] GetLineTrackDataFromPattern(Pattern renoisePattern, SequencerTrack[] sequencerTracks, int patternIndex)
        {
            int numRows = renoisePattern.NumberOfLines;
            int numChannels = GetNumChannels(sequencerTracks);
            int patternDataSize = numRows * numChannels;

            TrackLineData[] patternStructsData = new TrackLineData[patternDataSize];

            // this is the channel index based to all renoise columns for track
            int channelIndex = 0;

            // iterate tracks
            foreach (var patternTrackIterator in renoisePattern.Tracks.PatternTrack.WithIndex())
            {
                int track = patternTrackIterator.Index;
                PatternTrack patternTrack = patternTrackIterator.Value;
                int numVisibleColumnsTrack = sequencerTracks[track].NumberOfVisibleNoteColumns;
                int maxVisibleColumnIndex = numVisibleColumnsTrack - 1;

                if (patternTrack.Lines != null)
                {
                    // iterate all lines (and subcolumns) for current track
                    foreach (var line in patternTrack.Lines)
                    {
                        // row index starts from 0
                        int row = line.index;

                        if (row >= numRows)
                            continue;

                        // note columns section
                        if (line.NoteColumns != null && line.NoteColumns.NoteColumn != null)
                        {
                            // iterate note columns for current line
                            foreach (var noteColumnIterator in line.NoteColumns.NoteColumn.WithIndex())
                            {
                                int column = noteColumnIterator.Index;

                                if (column > maxVisibleColumnIndex)
                                    continue;

                                try
                                {
                                    var noteColumn = noteColumnIterator.Value;

                                    string note = NullIfEmpty(noteColumn.Note);
                                    string instrument = NullIfEmpty(noteColumn.Instrument);
                                    string volume = NullIfEmpty(noteColumn.Volume);
                                    string panning = NullIfEmpty(noteColumn.Panning);
                                    string delay = NullIfEmpty(noteColumn.Delay);

                                    int trackAssigned = channelIndex + column;
                                    int posInPattern = (row * numChannels) + trackAssigned;

                                    if (note != null || instrument != null || volume != null || panning != null || delay != null)
                                    {
                                        patternStructsData[posInPattern].IsSet = true;

                                        patternStructsData[posInPattern].Track = trackAssigned;
                                        patternStructsData[posInPattern].Row = row;
                                        patternStructsData[posInPattern].Note = note;
                                        patternStructsData[posInPattern].Instrument = instrument;
                                        patternStructsData[posInPattern].Volume = volume;
                                        patternStructsData[posInPattern].Panning = panning;
                                        patternStructsData[posInPattern].Delay = delay;

                                        System.Diagnostics.Debug.WriteLine(String.Format(
                                            "row: {0} column: {1} track: {2} note: {3} volume {4} panning {5} delay {6}",
                                                row, column, track, note, volume, panning, delay)
                                        );
                                    }
                                }
                                catch (Exception e)
                                {
                                    // per-cell fault tolerance: keep every other cell intact
                                    OnReportProgress(new EventReportProgressArgs(
                                        ConversionDiagnostics.FormatError(String.Format("pattern {0}, row {1}, track {2}, note column {3} parsing", patternIndex, row, track, column), e), MsgType.ERROR));
                                }
                            }
                        }

                        // effect columns section
                        if (line.EffectColumns != null && line.EffectColumns.EffectColumn != null)
                        {
                            // iterate effect columns for current line
                            foreach (var noteColumnIterator in line.EffectColumns.EffectColumn.WithIndex())
                            {
                                int column = noteColumnIterator.Index;

                                if (column > 0 || column > maxVisibleColumnIndex)
                                    continue;

                                try
                                {
                                    var noteColumn = noteColumnIterator.Value;

                                    string effectnumber = NullIfEmpty(noteColumn.Number);
                                    string effectvalue = NullIfEmpty(noteColumn.Value);

                                    int trackAssigned = channelIndex;

                                    if (effectnumber != null || effectvalue != null)
                                    {
                                        // spreads column effects for all the track sub-columns
                                        for (int iCol = 0; iCol < numVisibleColumnsTrack; iCol++)
                                        {
                                            int posInPattern = (row * numChannels) + trackAssigned + iCol;

                                            patternStructsData[posInPattern].IsSet = true;

                                            patternStructsData[posInPattern].Track = trackAssigned;
                                            patternStructsData[posInPattern].Row = row;
                                            patternStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                            patternStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);

                                            System.Diagnostics.Debug.WriteLine(String.Format(
                                                "row: {0} column: {1} track: {2} effect: {3} value: {4}", row, iCol, track, effectnumber, effectvalue)
                                            );
                                        }
                                    }
                                }
                                catch (Exception e)
                                {
                                    OnReportProgress(new EventReportProgressArgs(
                                        ConversionDiagnostics.FormatError(String.Format("pattern {0}, row {1}, track {2}, effect column {3} parsing", patternIndex, row, track, column), e), MsgType.ERROR));
                                }
                            }
                        }
                    }
                }

                channelIndex += sequencerTracks[track].NumberOfVisibleNoteColumns;

            }

            return patternStructsData;
        }
#endif
    }
}
