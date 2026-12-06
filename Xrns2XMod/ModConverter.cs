using System;
using System.IO;
using System.Linq;
using System.Globalization;
using Un4seen.Bass;
using Xrns2XMod.Properties;

namespace Xrns2XMod
{
    public class ModConverter : IConverter
    {
        private ModUtils modUtils;
        private XrnsManager xrnsManager;

        public ModSettings Settings { get; set; }
        public SongData ConvertedSongData { get; private set; }

        public event ProgressHandler EventProgress;

        protected virtual void OnReportProgress(EventReportProgressArgs e)
        {
            if (EventProgress != null)
                EventProgress(this, e);
        }

        public ModConverter(string srcFileName)
        {
            xrnsManager = new XrnsManager(srcFileName);
        }

        private void Init(SongData songData)
        {
            const int initialTickPerRow = 6;
            int ticksPerRow = initialTickPerRow;

            PROTRACKER_COMPATIBILITY_MODE forceProTrackerCompatibility = Settings.ForceProTrackerCompatibility;
            int portamentoAccuracyLossThreshold = Settings.PortamentoLossThreshold;
            bool NtscMode = Settings.NtscMode;

            modUtils = new ModUtils(songData, ticksPerRow, forceProTrackerCompatibility, portamentoAccuracyLossThreshold, NtscMode);
        }

        const int maxInstruments = 31;
        const int minChannels = 4;

        public byte[] Convert(SongData songData)
        {
            if (!CheckRequirements(songData))
                return null;

            MemoryStream songDataStream = new MemoryStream();
            Init(songData);

            // 初始化转换状态数据容器（供 Diff 导出）
            InitializeConvertedSongData(songData);

            byte[] songNameData = this.GetModNameData(songData.Name);
            byte[] samplesData = this.GetAllSamplesData(songData.Instruments);
            byte[] songLenData = this.GetSongLengthData(songData.PatternOrderTable.Length);
            byte[] patternSequences = this.GetPatternSequenceData(songData.PatternOrderTable);
            byte[] channelsData = this.GetChannelsNumData(songData.NumChannels);
            byte[] patternsData = this.GetAllPatternsData(songData.Patterns, songData.Instruments, songData.NumChannels, songData.NumMasterTracksColumns, patternSequences);

            songDataStream.Write(songNameData, 0, songNameData.Length);
            songDataStream.Write(samplesData, 0, 930);
            songDataStream.Write(songLenData, 0, songLenData.Length);
            songDataStream.Write(patternSequences, 0, patternSequences.Length);
            songDataStream.Write(channelsData, 0, channelsData.Length);
            songDataStream.Write(patternsData, 0, patternsData.Length);
            songDataStream.Write(samplesData, 930, samplesData.Length - 930);

            return songDataStream.ToArray();
        }

        private void InitializeConvertedSongData(SongData source)
        {
            ConvertedSongData = new SongData
            {
                Name = source.Name,
                RestartPosition = source.RestartPosition,
                NumChannels = source.NumChannels,
                NumInstruments = Math.Min(source.Instruments.Length, maxInstruments),
                NumMasterTracksColumns = source.NumMasterTracksColumns,
                InitialBPM = source.InitialBPM,
                LinesPerBeat = source.LinesPerBeat,
                TicksPerLine = 6,
                PatternOrderTable = (byte[])source.PatternOrderTable.Clone(),
                Patterns = new PatternData[source.Patterns.Length],
                Instruments = new InstrumentData[Math.Min(source.Instruments.Length, maxInstruments)]
            };

            for (int i = 0; i < ConvertedSongData.Instruments.Length; i++)
            {
                ConvertedSongData.Instruments[i] = new InstrumentData
                {
                    Name = source.Instruments[i].Name,
                    Samples = new SampleData[source.Instruments[i].Samples.Length]
                };
            }

            for (int p = 0; p < source.Patterns.Length; p++)
            {
                ConvertedSongData.Patterns[p] = new PatternData
                {
                    NumRows = source.Patterns[p].NumRows,
                    TracksLineData = new TrackLineData[source.Patterns[p].TracksLineData.Length],
                    MasterTrackLineData = new MasterTrackLineData[source.Patterns[p].MasterTrackLineData.Length]
                };
            }
        }

        private bool CheckRequirements(SongData songData)
        {
            if (songData.NumChannels < minChannels)
                throw new ConversionException("MOD format requires a minimum of 4 channels");
            return true;
        }

        private byte[] GetModNameData(string name)
        {
            byte[] data = new byte[20];
            Array.Copy(Utility.GetBytesFromString(name, 20), 0, data, 0, 20);
            return data;
        }

        private byte[] GetAllSamplesData(InstrumentData[] instruments)
        {
            const int sampleInfoSize = 930;
            const float PalFreq = 7093789.2f;
            const float NtscFreq = 7159090.0f;
            float SysFreq = Settings.NtscMode ? NtscFreq : PalFreq;
            int noteIndexMax = (Settings.ForceProTrackerCompatibility == PROTRACKER_COMPATIBILITY_MODE.A3MAX) ? ModUtils.NOTE_VALUE_A3 : ModUtils.NOTE_VALUE_B3;
            const int maxSampleLengthMOD = 65536;

            int totalInstruments = Math.Min(instruments.Length, maxInstruments);
            byte[] sampleInfo = new byte[sampleInfoSize];
            MemoryStream ms4SampleData = new MemoryStream();

            for (int i = 0; i < sampleInfo.Length; i += 30)
            {
                sampleInfo[i + 29] = 1;
            }

            int offset = 0;

            for (int ci = 0; ci < totalInstruments; ci++)
            {
                OnReportProgress(new EventReportProgressArgs(String.Format("Processing Sample {0}/{1} - {2}", (ci + 1), totalInstruments, instruments[ci].Name)));

                byte[] sampleData = new byte[0];

                try
                {
                    SampleStreamInfo originalSample = xrnsManager.GetSampleStreamInfo(ci, 0);

                    if (originalSample.Format != FORMAT.NONE)
                    {
                        int handle = BassWrapper.GetBassStream(originalSample);
                        BASS_CHANNELINFO bassChannelInfo = BassWrapper.GetBassChannelInfo(handle);
                        int origres = bassChannelInfo.origres != 0 ? bassChannelInfo.origres : 8;
                        long sampleLength = Bass.BASS_ChannelGetLength(handle);

                        int sampleRate;
                        string freqFromIniStr = instruments[ci].Samples.Length > 0 ? instruments[ci].Samples[0].SampleFreq : null;

                        int freqFromIni = 0;
                        int noteIndex = 0;
                        int period = 0;

                        if (freqFromIniStr == null || freqFromIniStr.Equals("Low"))
                            noteIndex = ModUtils.NOTE_VALUE_C2;
                        else if (freqFromIniStr.Equals("High"))
                            noteIndex = ModUtils.NOTE_VALUE_C3;
                        else if (freqFromIniStr.Equals("Maximum") || freqFromIniStr.Equals("Max"))
                            noteIndex = noteIndexMax;
                        else if (freqFromIniStr.Equals("Original"))
                            freqFromIni = bassChannelInfo.freq;
                        else if (freqFromIniStr.Length == 3)
                            period = modUtils.GetModNote(freqFromIniStr);
                        else
                            int.TryParse(freqFromIniStr, out freqFromIni);

                        if (freqFromIni > 0)
                            sampleRate = freqFromIni;
                        else if (noteIndex > 0)
                            sampleRate = (int)Math.Round(SysFreq / (ModUtils.PeriodsRange[noteIndex] * 2));
                        else if (period > 0)
                            sampleRate = (int)Math.Round(SysFreq / ((float)period * 2.0f));
                        else
                            sampleRate = (int)Math.Round(SysFreq / (ModUtils.PeriodsRange[ModUtils.NOTE_VALUE_C2] * 2));

                        int mixer = BassWrapper.PlugChannelToMixer(handle, sampleRate, 1, 8);

                        if (Settings.VolumeScalingMode == VOLUME_SCALING_MODE.SAMPLE && instruments[ci].Samples[0].Volume != 1.0f)
                        {
                            BassWrapper.AdjustSampleVolume(handle, mixer, instruments[ci].Samples[0].Volume);
                        }

                        Stream stream = BassWrapper.GetModEncodedSample(mixer, sampleLength, Settings.ForceProTrackerCompatibility);
                        Bass.BASS_StreamFree(handle);
                        Bass.BASS_StreamFree(mixer);

                        modUtils.StoreSampleInfo(ci, (int)sampleLength, (int)stream.Length, sampleRate, bassChannelInfo.chans, origres,
                            instruments[ci].Samples[0].RelNoteNumber, instruments[ci].Samples[0].FineTune, instruments[ci].Samples[0].Transpose);

                        // 容错处理：采样过大时进行截断并记录严重警告/错误日志，禁止抛出异常中断全局
                        if (stream.Length > maxSampleLengthMOD)
                        {
                            OnReportProgress(new EventReportProgressArgs(
                                String.Format("Sample {0} exceeds max MOD size ({1} bytes). Clamping to {2} bytes.", (ci + 1), stream.Length, maxSampleLengthMOD),
                                MsgType.ERROR));
                            byte[] fullBytes = Utility.GetBytesFromStream(stream, maxSampleLengthMOD);
                            sampleData = new byte[maxSampleLengthMOD];
                            Array.Copy(fullBytes, sampleData, maxSampleLengthMOD);
                        }
                        else
                        {
                            sampleData = Utility.GetBytesFromStream(stream, stream.Length);
                        }
                        stream.Close();
                    }
                }
                catch (Exception e)
                {
                    OnReportProgress(new EventReportProgressArgs(string.Format("Error processing instrument sample {0}", ci), e));
                    sampleData = new byte[0];
                }

                if (instruments[ci].Samples.Length > 0)
                {
                    Array.Copy(Utility.GetBytesFromString(instruments[ci].Name, 22), 0, sampleInfo, offset, 22);
                    offset += 22;

                    Utility.PutInt2InByteArray((sampleData.Length / 2), true, sampleInfo, offset);
                    offset += 2;

                    sampleInfo[offset++] = (byte)(modUtils.GetSampleFineTune(ci) >> 4 & 0x0F);
                    sampleInfo[offset++] = instruments[ci].Samples[0].DefaultVolume;

                    if (sampleData.Length > 0 && !instruments[ci].Samples[0].LoopMode.Equals("Off", StringComparison.OrdinalIgnoreCase))
                    {
                        Utility.PutInt2InByteArray(modUtils.GetLoopValue(instruments[ci].Samples[0].LoopStart, ci), true, sampleInfo, offset);
                        offset += 2;
                        Utility.PutInt2InByteArray(modUtils.GetLoopValue(instruments[ci].Samples[0].LoopEnd - instruments[ci].Samples[0].LoopStart, ci), true, sampleInfo, offset);
                        offset += 2;
                    }
                    else
                    {
                        offset += 4;
                    }

                    ms4SampleData.Write(sampleData, 0, sampleData.Length);
                }
                else
                {
                    offset += 30;
                }
            }

            ms4SampleData.Seek(0, SeekOrigin.Begin);
            byte[] sampleChunkData = Utility.GetBytesFromStream(ms4SampleData, ms4SampleData.Length);
            byte[] allSampleData = new byte[sampleInfoSize + sampleChunkData.Length];
            Array.Copy(sampleInfo, 0, allSampleData, 0, sampleInfo.Length);
            Array.Copy(sampleChunkData, 0, allSampleData, sampleInfoSize, sampleChunkData.Length);

            return allSampleData;
        }

        private byte[] GetSongLengthData(int numPatterns)
        {
            return new byte[] { (byte)numPatterns, 0x7F };
        }

        private byte[] GetPatternSequenceData(byte[] patternOrderTable)
        {
            const int patternSeqLen = 128;
            byte[] data = new byte[patternSeqLen];
            int limit = Math.Min(patternOrderTable.Length, patternSeqLen);
            Array.Copy(patternOrderTable, 0, data, 0, limit);
            return data;
        }

        private byte[] GetAllPatternsData(PatternData[] patternsData, InstrumentData[] instruments,
            int numChannels, int numMasterTrackColumns, byte[] patternSequences)
        {
            int maxPatternNumberToStore = 0;
            foreach (int value in patternSequences)
                if (maxPatternNumberToStore < value) maxPatternNumberToStore = value;

            MemoryStream patternsStreamData = new MemoryStream();
            byte[] distinctPatternSequences = patternSequences.Distinct().ToArray();

            for (int i = 0; i <= maxPatternNumberToStore; i++)
            {
                int currentPattern = distinctPatternSequences[i];
                OnReportProgress(new EventReportProgressArgs(String.Format("Processing pattern {0}/{1}", currentPattern, maxPatternNumberToStore)));

                byte[] data = GetPatternData(patternsData[currentPattern], numChannels, numMasterTrackColumns, currentPattern);
                patternsStreamData.Seek(data.Length * currentPattern, SeekOrigin.Begin);
                patternsStreamData.Write(data, 0, data.Length);
            }

            return patternsStreamData.ToArray();
        }

        private byte[] GetPatternData(PatternData patternData, int numChannels, int numMasterTrackColumns, int patternIndex)
        {
            const int numRows4Pattern = 64;
            const int totalData4EachTrackLine = 4;
            int maxTrackLinesInPattern = numRows4Pattern * numChannels;

            byte[] data = new byte[numRows4Pattern * totalData4EachTrackLine * numChannels];
            int cyclesToDo = Math.Min(patternData.NumRows * numChannels, maxTrackLinesInPattern);

            byte[] masterTrackCommand = new byte[2];
            bool isMasterTrackCommandUsed = false;
            const int maxMasterTrackColumnToParse = 0;
            int numMasterTrackColumnsToParse = Math.Min(maxMasterTrackColumnToParse, numMasterTrackColumns);

            int currentMasterTrackIndex = 0;
            int masterTrackIndexLimitForCurrentRow = 0;

            for (int i = 0; i < cyclesToDo; i++)
            {
                int currentRow = i / numChannels;
                int currentChannel = (i % numChannels) + 1;
                int offset = i * totalData4EachTrackLine;

                try
                {
                    modUtils.ComputeTickPerRowForCurrentLine(patternData.TracksLineData, i, numChannels);

                    if (currentChannel == 1)
                    {
                        isMasterTrackCommandUsed = false;
                        currentMasterTrackIndex = currentRow * numMasterTrackColumns;
                        masterTrackIndexLimitForCurrentRow = currentMasterTrackIndex + numMasterTrackColumnsToParse;
                    }

                    while (currentMasterTrackIndex < masterTrackIndexLimitForCurrentRow && !isMasterTrackCommandUsed)
                    {
                        if (currentMasterTrackIndex < patternData.MasterTrackLineData.Length)
                        {
                            MasterTrackLineData masterTrackLineData = patternData.MasterTrackLineData[currentMasterTrackIndex];
                            if (masterTrackLineData.IsSet)
                            {
                                masterTrackCommand = modUtils.GetCommandsFromMasterTrack(masterTrackLineData.EffectNumber, masterTrackLineData.EffectValue);
                                if (masterTrackCommand[0] + masterTrackCommand[1] > 0)
                                {
                                    isMasterTrackCommandUsed = true;
                                }
                            }
                        }
                        currentMasterTrackIndex++;
                    }

                    TrackLineData trackLineData = patternData.TracksLineData[i];

                    int sampleNumber = 0;
                    int period = 0;
                    int effectNum = 0;
                    int effectVal = 0;
                    bool isEffectCommandUsed = false;

                    if (trackLineData.IsSet || isMasterTrackCommandUsed)
                    {
                        if (trackLineData.Instrument != null)
                        {
                            short instVal;
                            if (short.TryParse(trackLineData.Instrument, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out instVal))
                            {
                                sampleNumber = instVal + 1;
                            }
                        }

                        if (trackLineData.Note != null)
                        {
                            try
                            {
                                bool isTonePortamentoTriggered = modUtils.IsTonePortamentoTriggered(trackLineData.EffectNumber, trackLineData.Volume, trackLineData.Panning);
                                period = modUtils.GetModNote(trackLineData.Note, sampleNumber - 1, currentChannel - 1, isTonePortamentoTriggered);
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs(string.Format("Failed mapping Note '{0}' to MOD period", trackLineData.Note), e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (trackLineData.EffectNumber != null)
                        {
                            try
                            {
                                byte[] values = modUtils.GetModEffect(trackLineData.EffectNumber, trackLineData.EffectValue, sampleNumber, currentChannel - 1, period != 0);
                                if ((values[0] + values[1]) > 0)
                                {
                                    isEffectCommandUsed = true;
                                    effectNum = values[0];
                                    effectVal = values[1];
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs("MOD Effect parse error", e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (!isEffectCommandUsed && trackLineData.Volume != null)
                        {
                            try
                            {
                                byte[] values = modUtils.TransposeVolumeToCommandEffect(trackLineData.Volume, sampleNumber, currentChannel - 1, period != 0);
                                if ((values[0] + values[1]) > 0)
                                {
                                    isEffectCommandUsed = true;
                                    effectNum = values[0];
                                    effectVal = values[1];
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs("MOD Volume column transpose error", e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (!isEffectCommandUsed && trackLineData.Delay != null)
                        {
                            try
                            {
                                byte[] values = modUtils.TransposeDelayToCommandEffect(trackLineData.Delay);
                                if ((values[0] + values[1]) > 0)
                                {
                                    isEffectCommandUsed = true;
                                    effectNum = values[0];
                                    effectVal = values[1];
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs("MOD Delay column transpose error", e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (!isEffectCommandUsed && isMasterTrackCommandUsed)
                        {
                            isEffectCommandUsed = true;
                            effectNum = masterTrackCommand[0];
                            effectVal = masterTrackCommand[1];
                            isMasterTrackCommandUsed = false;
                        }
                    }

                    // 填充用于 Diff 的转换后快照
                    ConvertedSongData.Patterns[patternIndex].TracksLineData[i] = new TrackLineData
                    {
                        IsSet = true,
                        Row = currentRow,
                        Track = currentChannel,
                        Note = period > 0 ? period.ToString(CultureInfo.InvariantCulture) : null,
                        Instrument = sampleNumber > 0 ? sampleNumber.ToString("X2") : null,
                        EffectNumber = effectNum > 0 ? effectNum.ToString("X1") : null,
                        EffectValue = effectVal > 0 ? effectVal.ToString("X2") : null
                    };

                    data[offset] = (byte)((sampleNumber & 0xf0) + ((period & 0xf00) >> 8));
                    data[offset + 1] = (byte)(period & 0xff);
                    data[offset + 2] = (byte)(((sampleNumber & 0xf) << 4) + (effectNum & 0xf));
                    data[offset + 3] = (byte)effectVal;
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs("Fatal error in MOD track row generation. Skipping cell.", ex, patternIndex, currentRow, currentChannel));
                }
            }

            return data;
        }

        private byte[] GetChannelsNumData(int numChannels)
        {
            byte[] data = new byte[4];
            char[] ncstr = numChannels == 4 ? "M.K.".ToCharArray() : (numChannels.ToString() + "CHN").ToCharArray();
            byte[] buffer = Utility.GetBytesFromString(new string(ncstr), 4);
            Array.Copy(buffer, 0, data, 0, buffer.Length);
            return data;
        }
    }
}
