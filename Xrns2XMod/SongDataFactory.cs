using ICSharpCode.SharpZipLib.Zip;
using System;
using System.Collections.Generic;
using System.Globalization;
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

        protected void OnReportProgress(EventReportProgressArgs e)
        {
            if (ReportProgress != null)
                ReportProgress(null, e);
        }

        private int GetMasterTracksTotalColumns(SequencerMasterTrack[] sequencerMasterTrack)
        {
            if (sequencerMasterTrack == null || sequencerMasterTrack.Length == 0) return 1;
            return sequencerMasterTrack[0].NumberOfVisibleEffectColumns;
        }

        public RenoiseSong ExtractRenoiseSong(string filename)
        {
            FileStream fs = null;
            ZipFile zipFile = null;
            StreamReader songStream = null;

            try
            {
                fs = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read);
                zipFile = new ZipFile(fs);
                ZipEntry zipEntry = zipFile.GetEntry("Song.xml");
                if (zipEntry == null)
                {
                    throw new FileNotFoundException("Entry 'Song.xml' was not found inside XRNS archive.");
                }

                songStream = new StreamReader(zipFile.GetInputStream(zipEntry));
                XmlSerializer xmlSerializer = new XmlSerializer(typeof(RenoiseSong));
                return (RenoiseSong)xmlSerializer.Deserialize(songStream);
            }
            finally
            {
                if (songStream != null) songStream.Close();
                if (zipFile != null) zipFile.Close();
                if (fs != null) fs.Close();
            }
        }

        private int GetNumChannels(SequencerTrack[] sequencerTracks)
        {
            if (sequencerTracks == null) return 0;
            return sequencerTracks.Sum((o) => o.NumberOfVisibleNoteColumns);
        }

        public SongData ExtractSongData(RenoiseSong renoiseSong, string filename)
        {
            SongData songData = new SongData();

            int masterTracksTotalColumns = GetMasterTracksTotalColumns(renoiseSong.Tracks.SequencerMasterTrack);

            songData.Name = renoiseSong.GlobalSongData != null ? renoiseSong.GlobalSongData.SongName : string.Empty;
            songData.LinesPerBeat = renoiseSong.GlobalSongData != null ? renoiseSong.GlobalSongData.LinesPerBeat : 4;
            songData.SampleOffsetCompatibilityMode = renoiseSong.GlobalSongData != null && renoiseSong.GlobalSongData.SampleOffsetCompatibilityMode;
            songData.PitchCompatibilityMode = renoiseSong.GlobalSongData != null && renoiseSong.GlobalSongData.PitchEffectsCompatibilityMode;
            songData.PlaybackEngineVersion = renoiseSong.GlobalSongData != null ? renoiseSong.GlobalSongData.PlaybackEngineVersion : 1;
            songData.TicksPerLine = renoiseSong.GlobalSongData != null ? renoiseSong.GlobalSongData.TicksPerLine : 12;
            songData.NumChannels = GetNumChannels(renoiseSong.Tracks.SequencerTrack);
            songData.NumInstruments = (renoiseSong.Instruments != null && renoiseSong.Instruments.Instrument != null) ? renoiseSong.Instruments.Instrument.Length : 0;
            songData.NumMasterTracksColumns = masterTracksTotalColumns;

            short bpm = 125;
            if (renoiseSong.GlobalSongData != null && !string.IsNullOrEmpty(renoiseSong.GlobalSongData.BeatsPerMin))
            {
                short.TryParse(renoiseSong.GlobalSongData.BeatsPerMin, NumberStyles.Integer, CultureInfo.InvariantCulture, out bpm);
            }
            songData.InitialBPM = bpm;

            if (renoiseSong.PatternSequence != null && renoiseSong.PatternSequence.LoopSelection != null)
            {
                songData.RestartPosition = renoiseSong.PatternSequence.LoopSelection.CursorPos;
            }

            if (renoiseSong.PatternSequence != null && renoiseSong.PatternSequence.SequenceEntries != null && renoiseSong.PatternSequence.SequenceEntries.SequenceEntry != null)
            {
                songData.PatternOrderTable = GetPatternOrderTable(renoiseSong.PatternSequence.SequenceEntries.SequenceEntry);
            }
            else
            {
                songData.PatternOrderTable = new byte[0];
            }

            if (renoiseSong.Instruments != null && renoiseSong.Instruments.Instrument != null)
            {
                songData.Instruments = GetInstrumentsData(renoiseSong.Instruments.Instrument);
            }
            else
            {
                songData.Instruments = new InstrumentData[0];
            }

            if (renoiseSong.PatternPool != null && renoiseSong.PatternPool.Patterns != null && renoiseSong.PatternPool.Patterns.Pattern != null)
            {
                songData.Patterns = GetPatternData(renoiseSong.PatternPool.Patterns.Pattern, renoiseSong.Tracks.SequencerTrack, masterTracksTotalColumns);
            }
            else
            {
                songData.Patterns = new PatternData[0];
            }

            LoadFromIni(songData, filename);

            return songData;
        }

        private void LoadFromIni(SongData songData, string inputFile)
        {
            try
            {
                IniWrapper iniWrapper = new IniWrapper(inputFile, false);
                if (iniWrapper.IsIniLoad)
                {
                    for (int ci = 0; ci < songData.NumInstruments; ci++)
                    {
                        if (songData.Instruments[ci].Samples == null) continue;
                        for (int si = 0; si < songData.Instruments[ci].Samples.Length; si++)
                        {
                            songData.Instruments[ci].Samples[si].DefaultVolume = (byte)iniWrapper.ReadDefaultVolumeSample(ci, si);
                            songData.Instruments[ci].Samples[si].SampleFreq = iniWrapper.ReadFreqSample(ci, si);
                            songData.Instruments[ci].Samples[si].SincInterpolationPoints = (int)iniWrapper.ReadSincInterpolationPoints(ci, si);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                OnReportProgress(new EventReportProgressArgs("Failed loading INI overrides: " + ex.Message, ex));
            }
        }

        private byte[] GetPatternOrderTable(PatternSequenceEntry[] sequenceEntry)
        {
            byte[] patternSequence = new byte[sequenceEntry.Length];
            for (int i = 0; i < sequenceEntry.Length; i++)
            {
                patternSequence[i] = (byte)sequenceEntry[i].Pattern;
            }
            return patternSequence;
        }

#if RENOISE_37  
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
      
                    instrumentsData[ci].KeyMap = new int[120];  
                    bool sampleExists = renoiseInstruments[ci].Samples != null && renoiseInstruments[ci].Samples.Sample != null;  
      
                    if (sampleExists)  
                    {  
                        SampleSplitMapping[] noteOnMappings =  
                            (renoiseInstruments[ci].SampleSplitMap != null && renoiseInstruments[ci].SampleSplitMap.NoteOnMappings != null)  
                            ? renoiseInstruments[ci].SampleSplitMap.NoteOnMappings.NoteOnMapping  
                            : null;  
      
                        if (noteOnMappings != null)  
                        {  
                            foreach (SampleSplitMapping mapping in noteOnMappings)  
                            {  
                                int noteEnd = Math.Min(mapping.NoteEnd, 119);  
                                for (int i = Math.Max(0, mapping.NoteStart); i <= noteEnd; i++)  
                                    instrumentsData[ci].KeyMap[i] = mapping.SampleIndex;  
                            }  
                        }  
      
                        instrumentsData[ci].Samples = GetSamplesData(renoiseInstruments[ci].Samples.Sample, noteOnMappings);  
                    }  
                    else  
                    {  
                        instrumentsData[ci].Samples = new SampleData[0];  
                    }  
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Error extracting Instrument {0}", ci), ex));
                    if (instrumentsData[ci].Samples == null) instrumentsData[ci].Samples = new SampleData[0];
                    if (instrumentsData[ci].KeyMap == null) instrumentsData[ci].KeyMap = new int[120];
                }
            }  
  
            return instrumentsData;  
        }  
  
        private SampleData[] GetSamplesData(InstrumentSample[] renoiseSamples, SampleSplitMapping[] noteOnMappings)  
        {  
            const int DefaultSampleVolume = 64;  
            const int DefaultSincInterpolationPoints = 2;  
  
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
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Error parsing sample metadata at index {0}", si), ex));
                }
            }  
  
            if (noteOnMappings != null)  
            {  
                bool warningKeyMapFound = false;  
                foreach (SampleSplitMapping mapping in noteOnMappings)  
                {  
                    int sampleIndex = mapping.SampleIndex;  
                    if (sampleIndex < 0 || sampleIndex >= samples.Length) continue;  
  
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

                    if (renoiseInstruments[ci].SampleGenerator != null &&
                        renoiseInstruments[ci].SampleGenerator.ModulationSets != null &&
                        renoiseInstruments[ci].SampleGenerator.ModulationSets.ModulationSet != null &&
                        renoiseInstruments[ci].SampleGenerator.ModulationSets.ModulationSet.Length > 0)
                    {
                        SampleModulationSet sms = renoiseInstruments[ci].SampleGenerator.ModulationSets.ModulationSet[0];
                        if (sms != null && sms.Devices != null)
                        {
                            if (sms.Devices.SampleCompatibilityModulationDevice != null)
                            {
                                foreach (SampleCompatibilityModulationDevice scmd in sms.Devices.SampleCompatibilityModulationDevice)
                                {
                                    switch (scmd.Target)
                                    {
                                        case SampleCompatibilityModulationDeviceTarget.Volume:
                                            instrumentsData[ci].VolumeEnabled = Convert.ToBoolean(scmd.IsActive.Value);
                                            instrumentsData[ci].EnvVolumePoints = scmd.EnvelopeNodes != null ? scmd.EnvelopeNodes.Points : null;
                                            instrumentsData[ci].VolumeFadeOut = scmd.EnvelopeDecay != null ? (int)scmd.EnvelopeDecay.Value : 0;
                                            instrumentsData[ci].VolumeSustainEnabled = scmd.EnvelopeSustainIsActive;
                                            instrumentsData[ci].VolumeSustainPoint = scmd.EnvelopeSustainPos;
                                            instrumentsData[ci].VolumeLoopEnabled = scmd.EnvelopeLoopMode != SampleCompatibilityModulationDeviceEnvelopeLoopMode.Off;
                                            instrumentsData[ci].VolumeLoopStart = scmd.EnvelopeLoopStart;
                                            instrumentsData[ci].VolumeLoopEnd = scmd.EnvelopeLoopEnd;
                                            break;
                                        case SampleCompatibilityModulationDeviceTarget.Panning:
                                            instrumentsData[ci].PanningEnabled = Convert.ToBoolean(scmd.IsActive.Value);
                                            instrumentsData[ci].EnvPanningPoints = scmd.EnvelopeNodes != null ? scmd.EnvelopeNodes.Points : null;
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
                                            instrumentsData[ci].VolumeEnabled = Convert.ToBoolean(semd.IsActive.Value);
                                            if (semd.Nodes != null && semd.Nodes.Points != null)
                                            {
                                                instrumentsData[ci].EnvVolumePoints = semd.Nodes.Points.Select((x) =>
                                                {
                                                    string[] parts = x.Split(',');
                                                    int p0;
                                                    int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out p0);
                                                    return ((int)Math.Round(p0 / DeltaValue)).ToString(CultureInfo.InvariantCulture) + ',' + (parts.Length > 1 ? parts[1] : "0");
                                                }).ToArray();
                                            }
                                            instrumentsData[ci].VolumeSustainEnabled = semd.SustainIsActive;
                                            instrumentsData[ci].VolumeSustainPoint = (int)(semd.SustainPos / DeltaValue);
                                            instrumentsData[ci].VolumeLoopEnabled = semd.LoopMode != SampleEnvelopeModulationDeviceLoopMode.Off;
                                            instrumentsData[ci].VolumeLoopStart = (int)(semd.LoopStart / DeltaValue);
                                            instrumentsData[ci].VolumeLoopEnd = (int)(semd.LoopEnd / DeltaValue);
                                            instrumentsData[ci].VolumeFadeOut = semd.Decay != null ? (int)semd.Decay.Value : 0;
                                            break;
                                        case SampleEnvelopeModulationDeviceTarget.Panning:
                                            instrumentsData[ci].PanningEnabled = Convert.ToBoolean(semd.IsActive.Value);
                                            if (semd.Nodes != null && semd.Nodes.Points != null)
                                            {
                                                instrumentsData[ci].EnvPanningPoints = semd.Nodes.Points.Select((x) =>
                                                {
                                                    string[] parts = x.Split(',');
                                                    int p0;
                                                    int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out p0);
                                                    return ((int)Math.Round(p0 / DeltaValue)).ToString(CultureInfo.InvariantCulture) + ',' + (parts.Length > 1 ? parts[1] : "0");
                                                }).ToArray();
                                            }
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
                    }

                    instrumentsData[ci].KeyMap = new int[120];
                    int sampleIndex = 0;
                    bool sampleExists = renoiseInstruments[ci].SampleGenerator != null && renoiseInstruments[ci].SampleGenerator.Samples != null;

                    if (sampleExists && renoiseInstruments[ci].SampleGenerator.Samples.Sample != null)
                    {
                        foreach (Sample noteMap in renoiseInstruments[ci].SampleGenerator.Samples.Sample)
                        {
                            if (noteMap.Mapping != null)
                            {
                                int nStart = Math.Max(0, (int)noteMap.Mapping.NoteStart);
                                int nEnd = Math.Min(119, (int)noteMap.Mapping.NoteEnd);
                                for (int i = nStart; i <= nEnd; i++)
                                    instrumentsData[ci].KeyMap[i] = sampleIndex;
                            }
                            sampleIndex++;
                        }
                        instrumentsData[ci].Samples = GetSamplesData(renoiseInstruments[ci].SampleGenerator.Samples.Sample);
                    }
                    else
                    {
                        instrumentsData[ci].Samples = new SampleData[0];
                    }
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Error reading instrument {0}", ci), ex));
                    if (instrumentsData[ci].Samples == null) instrumentsData[ci].Samples = new SampleData[0];
                    if (instrumentsData[ci].KeyMap == null) instrumentsData[ci].KeyMap = new int[120];
                }
            }

            return instrumentsData;
        }

        private SampleData[] GetSamplesData(Sample[] renoiseSamples)
        {
            const int DefaultSampleVolume = 64;
            const int DefaultSincInterpolationPoints = 2;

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
                    samples[si].RelNoteNumber = (sbyte)(renoiseSamples[si].Mapping != null ? renoiseSamples[si].Mapping.BaseNote : 48);
                    samples[si].DefaultVolume = DefaultSampleVolume;
                    samples[si].SincInterpolationPoints = DefaultSincInterpolationPoints;
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Error parsing sample structure at index {0}", si), ex));
                }
            }

            return samples;
        }
#endif

        private PatternData[] GetPatternData(Pattern[] renoisePatterns, SequencerTrack[] sequencerTracks, int numMasterTrackColumns)
        {
            PatternData[] patternsData = new PatternData[renoisePatterns.Length];

            for (int cp = 0; cp < renoisePatterns.Length; cp++)
            {
                try
                {
                    TrackLineData[] tracksLineData = GetLineTrackDataFromPattern(renoisePatterns[cp], sequencerTracks, cp);
                    MasterTrackLineData[] masterTracksLineData = GetMasterTrackDataFromPattern(renoisePatterns[cp], numMasterTrackColumns, cp);

                    patternsData[cp].TracksLineData = tracksLineData;
                    patternsData[cp].MasterTrackLineData = masterTracksLineData;
                    patternsData[cp].NumRows = renoisePatterns[cp].NumberOfLines;
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Unhandled error in pattern {0}", cp), ex, pattern: cp));
                    patternsData[cp].TracksLineData = new TrackLineData[0];
                    patternsData[cp].MasterTrackLineData = new MasterTrackLineData[0];
                    patternsData[cp].NumRows = renoisePatterns[cp].NumberOfLines;
                }
            }

            return patternsData;
        }

        private MasterTrackLineData[] GetMasterTrackDataFromPattern(Pattern renoisePattern, int numColumns, int patternIndex)
        {
            int numRows = renoisePattern.NumberOfLines;
            int totalMasterTracksData = numRows * numColumns;
            MasterTrackLineData[] masterTrackStructsData = new MasterTrackLineData[totalMasterTracksData];

            try
            {
                if (renoisePattern.Tracks != null && renoisePattern.Tracks.PatternMasterTrack != null &&
                    renoisePattern.Tracks.PatternMasterTrack.Length > 0 &&
                    renoisePattern.Tracks.PatternMasterTrack[0].Lines != null)
                {
                    for (int cl = 0; cl < renoisePattern.Tracks.PatternMasterTrack[0].Lines.Length; cl++)
                    {
                        var line = renoisePattern.Tracks.PatternMasterTrack[0].Lines[cl];
                        if (line == null || line.EffectColumns == null || line.EffectColumns.EffectColumn == null) continue;

                        int row = line.index;
                        if (row >= numRows) continue;

                        for (int cc = 0; cc < line.EffectColumns.EffectColumn.Length; cc++)
                        {
                            if (cc >= numColumns) break;

                            string effectnumber = line.EffectColumns.EffectColumn[cc].Number;
                            string effectvalue = line.EffectColumns.EffectColumn[cc].Value;

                            if (!string.IsNullOrEmpty(effectnumber) || !string.IsNullOrEmpty(effectvalue))
                            {
                                int posInPattern = (numColumns * row) + cc;
                                masterTrackStructsData[posInPattern].IsSet = true;
                                masterTrackStructsData[posInPattern].Row = row;
                                masterTrackStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                masterTrackStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                OnReportProgress(new EventReportProgressArgs(string.Format("Error extracting MasterTrack data for pattern {0}", patternIndex), ex, pattern: patternIndex));
            }

            return masterTrackStructsData;
        }

        private string ConvertNullEffectToZero(string value)
        {
            return string.IsNullOrEmpty(value) ? "00" : value;
        }

        private static string NullIfEmpty(string value)  
        {  
            if (string.IsNullOrEmpty(value) || value == ".." || value == "---")  
                return null;  
            return value;  
        }

        private TrackLineData[] GetLineTrackDataFromPattern(Pattern renoisePattern, SequencerTrack[] sequencerTracks, int patternIndex)
        {
            int numRows = renoisePattern.NumberOfLines;
            int numChannels = GetNumChannels(sequencerTracks);
            int patternDataSize = numRows * numChannels;

            TrackLineData[] patternStructsData = new TrackLineData[patternDataSize];

            if (renoisePattern.Tracks == null || renoisePattern.Tracks.PatternTrack == null)
            {
                return patternStructsData;
            }

            int channelIndex = 0;

            foreach (var patternTrackIterator in renoisePattern.Tracks.PatternTrack.WithIndex())
            {
                int track = patternTrackIterator.Index;
                PatternTrack patternTrack = patternTrackIterator.Value;
                if (track >= sequencerTracks.Length) break;

                int numVisibleColumnsTrack = sequencerTracks[track].NumberOfVisibleNoteColumns;
                int maxVisibleColumnIndex = numVisibleColumnsTrack - 1;

                if (patternTrack != null && patternTrack.Lines != null)
                {
                    foreach (var line in patternTrack.Lines)
                    {
                        if (line == null) continue;
                        int row = line.index;
                        if (row >= numRows) continue;

                        try
                        {
                            // 解析 Note 列
                            if (line.NoteColumns != null && line.NoteColumns.NoteColumn != null)
                            {
                                foreach (var noteColumnIterator in line.NoteColumns.NoteColumn.WithIndex())
                                {
                                    int column = noteColumnIterator.Index;
                                    if (column > maxVisibleColumnIndex) continue;

                                    var noteColumn = noteColumnIterator.Value;
                                    if (noteColumn == null) continue;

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
                                    }
                                }
                            }

                            // 解析 Effect 列
                            if (line.EffectColumns != null && line.EffectColumns.EffectColumn != null)
                            {
                                foreach (var noteColumnIterator in line.EffectColumns.EffectColumn.WithIndex())
                                {
                                    int column = noteColumnIterator.Index;
                                    if (column > 0 || column > maxVisibleColumnIndex) continue;

                                    var noteColumn = noteColumnIterator.Value;
                                    if (noteColumn == null) continue;

                                    string effectnumber = NullIfEmpty(noteColumn.Number);  
                                    string effectvalue = NullIfEmpty(noteColumn.Value);

                                    int trackAssigned = channelIndex;

                                    if (effectnumber != null || effectvalue != null)
                                    {
                                        for (int iCol = 0; iCol < numVisibleColumnsTrack; iCol++)
                                        {
                                            int posInPattern = (row * numChannels) + trackAssigned + iCol;

                                            patternStructsData[posInPattern].IsSet = true;
                                            patternStructsData[posInPattern].Track = trackAssigned + iCol;
                                            patternStructsData[posInPattern].Row = row;
                                            patternStructsData[posInPattern].EffectNumber = ConvertNullEffectToZero(effectnumber);
                                            patternStructsData[posInPattern].EffectValue = ConvertNullEffectToZero(effectvalue);
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            OnReportProgress(new EventReportProgressArgs(
                                string.Format("Parsing failed on line data (Pattern={0}, Track={1}, Row={2})", patternIndex, track, row),
                                ex, pattern: patternIndex, row: row, channel: track));
                        }
                    }
                }

                channelIndex += numVisibleColumnsTrack;
            }

            return patternStructsData;
        }
    }
}
