using System;
using System.IO;
using System.Globalization;
using Un4seen.Bass;
using Xrns2XMod.Properties;

namespace Xrns2XMod
{
    public class XMConverter : IConverter
    {
        private XMUtils xmUtils;
        private XrnsManager xrnsManager;

        public XmSettings Settings { get; set; }
        public SongData ConvertedSongData { get; private set; }

        public event ProgressHandler EventProgress;

        protected virtual void OnReportProgress(EventReportProgressArgs e)
        {
            if (EventProgress != null)
                EventProgress(this, e);
        }

        public XMConverter(string srcFileName)
        {
            xrnsManager = new XrnsManager(srcFileName);
        }

        private const int maxChannels = 64;
        private const int maxSampleVolume = 64;

        public byte[] Convert(SongData songData)
        {
            MemoryStream songDataStream = new MemoryStream();

            int ticksPerRow = Settings.TicksRow;
            xmUtils = new XMUtils(songData, ticksPerRow);

            // 初始化转换状态数据容器（供 Diff 导出）
            InitializeConvertedSongData(songData);

            byte[] xmHeader = this.GetXMHeaderData(songData, ticksPerRow);
            byte[] instruments = this.GetAllInstrumentsData(songData.Instruments);
            byte[] patterns = this.GetAllPatternsData(songData.Patterns, songData.Instruments, songData.NumChannels, songData.NumMasterTracksColumns);

            songDataStream.Write(xmHeader, 0, xmHeader.Length);
            songDataStream.Write(patterns, 0, patterns.Length);
            songDataStream.Write(instruments, 0, instruments.Length);

            return songDataStream.ToArray();
        }

        private void InitializeConvertedSongData(SongData source)
        {
            ConvertedSongData = new SongData
            {
                Name = source.Name,
                RestartPosition = source.RestartPosition,
                NumChannels = source.NumChannels,
                NumInstruments = source.NumInstruments,
                NumMasterTracksColumns = source.NumMasterTracksColumns,
                InitialBPM = Settings.Tempo != 0 ? Settings.Tempo : source.InitialBPM,
                LinesPerBeat = source.LinesPerBeat,
                TicksPerLine = Settings.TicksRow != 0 ? Settings.TicksRow : source.TicksPerLine,
                SampleOffsetCompatibilityMode = source.SampleOffsetCompatibilityMode,
                PitchCompatibilityMode = source.PitchCompatibilityMode,
                PlaybackEngineVersion = source.PlaybackEngineVersion,
                PatternOrderTable = (byte[])source.PatternOrderTable.Clone(),
                Patterns = new PatternData[source.Patterns.Length],
                Instruments = new InstrumentData[source.Instruments.Length]
            };

            for (int i = 0; i < source.Instruments.Length; i++)
            {
                ConvertedSongData.Instruments[i] = new InstrumentData
                {
                    Name = source.Instruments[i].Name,
                    KeyMap = (int[])source.Instruments[i].KeyMap.Clone(),
                    VolumeEnabled = source.Instruments[i].VolumeEnabled,
                    PanningEnabled = source.Instruments[i].PanningEnabled,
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

        public byte[] GetXMHeaderData(SongData songData, int ticksPerRow)
        {
            OnReportProgress(new EventReportProgressArgs("Processing XM Header"));
            const int xmHeaderSize = 80 + 256;
            byte[] headerStream = new byte[xmHeaderSize];
            const string progName = "Xrns2XMod";
            const string idText = "Extended Module: ";
            string trackerName = progName;
            const int headerSize = 80 - 60 + 256;
            const byte flags = 1;

            Array.Copy(Utility.GetBytesFromString(idText, 17), 0, headerStream, 0, 17);
            Array.Copy(Utility.GetBytesFromString(songData.Name, 20), 0, headerStream, 17, 20);
            headerStream[37] = 0x1A;
            Array.Copy(Utility.GetBytesFromString(trackerName, 20), 0, headerStream, 38, 20);
            headerStream[58] = 4;
            headerStream[59] = 1;

            Utility.PutInt4InByteArray(headerSize, headerStream, 60);
            Utility.PutInt2InByteArray(songData.PatternOrderTable.Length, headerStream, 64);
            Utility.PutInt2InByteArray(songData.RestartPosition, headerStream, 66);
            Utility.PutInt2InByteArray(songData.NumChannels, headerStream, 68);
            Utility.PutInt2InByteArray(songData.Patterns.Length, headerStream, 70);
            Utility.PutInt2InByteArray(songData.Instruments.Length, headerStream, 72);
            headerStream[74] = flags;
            Utility.PutInt2InByteArray(ticksPerRow, headerStream, 76);
            Utility.PutInt2InByteArray(Settings.Tempo, headerStream, 78);
            Array.Copy(songData.PatternOrderTable, 0, headerStream, 80, songData.PatternOrderTable.Length);

            return headerStream;
        }

        private byte[] GetAllInstrumentsData(InstrumentData[] instrumentsData)
        {
            MemoryStream outputStream = new MemoryStream();

            for (int ci = 0; ci < instrumentsData.Length; ci++)
            {
                byte[] instrumentHeader = this.GetInstrumentHeaderData(instrumentsData[ci]);
                outputStream.Write(instrumentHeader, 0, instrumentHeader.Length);

                Stream[] encodedSample = new Stream[instrumentsData[ci].Samples.Length];

                for (int si = 0; si < instrumentsData[ci].Samples.Length; si++)
                {
                    OnReportProgress(new EventReportProgressArgs(String.Format("Processing instrument {0}/{1}, sample {2}/{3} ", (ci + 1), instrumentsData.Length, (si + 1), instrumentsData[ci].Samples.Length)));

                    byte bps = 8;
                    int chans = 1;
                    int sampleRate = 0;
                    int sampleLength = 0;
                    int baseNote = 0;
                    int fineTune = 0;

                    try
                    {
                        SampleStreamInfo sampleStreamInfo = xrnsManager.GetSampleStreamInfo(ci, si);
                        if (sampleStreamInfo.Format != FORMAT.NONE)
                        {
                            int handle = BassWrapper.GetBassStream(sampleStreamInfo);
                            BASS_CHANNELINFO bassChannelInfo = BassWrapper.GetBassChannelInfo(handle);
                            int origres = bassChannelInfo.origres;

                            if (origres == 0)
                            {
                                OnReportProgress(new EventReportProgressArgs("Sample bps detection failed, assuming 16 bits by default", MsgType.WARNING));
                                origres = 16;
                            }

                            long originalSampleLength = Bass.BASS_ChannelGetLength(handle);
                            int mixer = BassWrapper.PlugChannelToMixer(handle, bassChannelInfo.freq, bassChannelInfo.chans, origres);

                            if (Settings.VolumeScalingMode == VOLUME_SCALING_MODE.SAMPLE && instrumentsData[ci].Samples[si].Volume != 1.0f)
                            {
                                BassWrapper.AdjustSampleVolume(handle, mixer, instrumentsData[ci].Samples[si].Volume);
                            }

                            Stream stream = BassWrapper.GetXMEncodedSample(mixer, originalSampleLength, bassChannelInfo.chans, origres);
                            Bass.BASS_StreamFree(handle);
                            Bass.BASS_StreamFree(mixer);

                            encodedSample[si] = stream;
                            bps = (byte)(origres > 8 ? 16 : 8);
                            chans = bassChannelInfo.chans;
                            sampleRate = bassChannelInfo.freq;
                            sampleLength = (int)encodedSample[si].Length;

                            xmUtils.StoreSampleInfo(ci, si, sampleLength, sampleRate, chans, bps, instrumentsData[ci].Samples[si].RelNoteNumber, instrumentsData[ci].Samples[si].FineTune, instrumentsData[ci].Samples[si].Transpose);
                            baseNote = xmUtils.GetSampleBaseNote(ci, si);
                            fineTune = xmUtils.GetSampleFineTune(ci, si);
                        }
                    }
                    catch (Exception e)
                    {
                        // 容错处理：记录堆栈并跳过坏采样，不抛出异常中断全局
                        OnReportProgress(new EventReportProgressArgs(string.Format("Failed encoding sample inst={0}, smp={1}", ci, si), e));
                        encodedSample[si] = new MemoryStream();
                    }

                    // 记录转换后采样信息
                    ConvertedSongData.Instruments[ci].Samples[si] = new SampleData
                    {
                        Name = instrumentsData[ci].Samples[si].Name,
                        Volume = instrumentsData[ci].Samples[si].Volume,
                        DefaultVolume = instrumentsData[ci].Samples[si].DefaultVolume,
                        LoopStart = instrumentsData[ci].Samples[si].LoopStart,
                        LoopEnd = instrumentsData[ci].Samples[si].LoopEnd,
                        FineTune = (sbyte)fineTune,
                        RelNoteNumber = (sbyte)baseNote
                    };

                    byte[] sampleHeaderBuffer = GetSampleHeaderData(instrumentsData[ci].Samples[si], baseNote, fineTune, sampleLength, bps, chans, sampleRate);
                    outputStream.Write(sampleHeaderBuffer, 0, sampleHeaderBuffer.Length);
                }

                for (int si = 0; si < encodedSample.Length; si++)
                {
                    if (encodedSample[si] != null && encodedSample[si].Length > 0)
                    {
                        encodedSample[si].Seek(0, SeekOrigin.Begin);
                        byte[] encodedSampleBuffer = Utility.GetBytesFromStream(encodedSample[si], encodedSample[si].Length);
                        outputStream.Write(encodedSampleBuffer, 0, encodedSampleBuffer.Length);
                        encodedSample[si].Close();
                    }
                }
            }

            return outputStream.ToArray();
        }

        private byte[] GetSampleHeaderData(SampleData sampleData, int baseNote, int fineTune, int sampleLen, byte bitsPerSample, int chans, int sampleRate)
        {
            MemoryStream stream = new MemoryStream();
            BinaryWriter writer = new BinaryWriter(stream);

            const byte deltaPackedSample = 0;
            const int maxNameLen = 22;
            bool isStereo = chans > 1;

            writer.Write(Utility.MakeByte4FromInt(sampleLen));
            writer.Write(Utility.MakeByte4FromInt(XMUtils.GetSampleLoopValue(sampleData.LoopStart, bitsPerSample, isStereo)));
            writer.Write(Utility.MakeByte4FromInt(XMUtils.GetSampleLoopValue((sampleData.LoopEnd - sampleData.LoopStart), bitsPerSample, isStereo)));
            writer.Write((byte)sampleData.DefaultVolume);
            writer.Write((sbyte)fineTune);

            byte loopMode = XMUtils.GetSampleLoopMode(sampleData.LoopMode);
            byte type = (byte)(loopMode + (bitsPerSample) + (isStereo ? 0x20 : 0));
            writer.Write(type);
            writer.Write(XMUtils.GetPanning(sampleData.Panning));
            writer.Write((sbyte)baseNote);
            writer.Write(deltaPackedSample);
            writer.Write(Utility.GetBytesFromString(sampleData.Name, maxNameLen));

            return stream.ToArray();
        }

        private byte[] GetInstrumentHeaderData(InstrumentData instrumentData)
        {
            const int instrumentSize = 0x107;
            const int instrumentNameLen = 22;
            const byte instrumentType = 0;

            int numberOfSamples = instrumentData.Samples.Length;
            byte[] instrumentHeaderStream = new byte[instrumentSize];

            Utility.PutInt4InByteArray(instrumentSize, instrumentHeaderStream, 0);
            Array.Copy(Utility.GetBytesFromString(instrumentData.Name, instrumentNameLen), 0, instrumentHeaderStream, 4, instrumentNameLen);
            instrumentHeaderStream[26] = instrumentType;
            Utility.PutInt2InByteArray(numberOfSamples, instrumentHeaderStream, 27);

            if (numberOfSamples > 0)
            {
                Utility.PutInt4InByteArray(0x28, instrumentHeaderStream, 29);
            }

            int offset = 33;
            for (int i = 0; i < 96; i++)
            {
                instrumentHeaderStream[offset++] = (byte)(instrumentData.KeyMap != null && i < instrumentData.KeyMap.Length ? instrumentData.KeyMap[i] : 0);
            }

            const int maxEnvPoints = 12;
            offset = 129;
            byte[] envVolumePoints = XMUtils.GetEnvelopePointsValue(instrumentData.EnvVolumePoints,
                instrumentData.VolumeSustainPoint, instrumentData.VolumeLoopStart, instrumentData.VolumeLoopEnd,
                instrumentData.VolumeSustainEnabled, instrumentData.VolumeLoopEnabled);

            int totalEnvVolumePoints = Math.Min(envVolumePoints.Length / 4, maxEnvPoints);
            Array.Copy(envVolumePoints, 0, instrumentHeaderStream, offset, totalEnvVolumePoints * 4);

            offset = 177;
            byte[] envPanningPoints = XMUtils.GetEnvelopePointsValue(instrumentData.EnvPanningPoints,
                instrumentData.PanningSustainPoint, instrumentData.PanningLoopStart, instrumentData.PanningLoopEnd,
                instrumentData.PanningSustainEnabled, instrumentData.PanningLoopEnabled);

            int totalEnvPanningPoints = Math.Min(envPanningPoints.Length / 4, maxEnvPoints);
            Array.Copy(envPanningPoints, 0, instrumentHeaderStream, offset, totalEnvPanningPoints * 4);

            offset = 225;
            instrumentHeaderStream[offset++] = (byte)(totalEnvVolumePoints);
            instrumentHeaderStream[offset++] = (byte)(totalEnvPanningPoints);

            offset = 227;
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envVolumePoints, instrumentData.VolumeSustainPoint);
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envVolumePoints, instrumentData.VolumeLoopStart);
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envVolumePoints, instrumentData.VolumeLoopEnd);
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envPanningPoints, instrumentData.PanningSustainPoint);
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envPanningPoints, instrumentData.PanningLoopStart);
            instrumentHeaderStream[offset++] = XMUtils.GetPointNumber(envPanningPoints, instrumentData.PanningLoopEnd);

            offset = 233;
            instrumentHeaderStream[offset++] = XMUtils.GetVolumePanningType(instrumentData.VolumeEnabled, instrumentData.VolumeSustainEnabled, instrumentData.VolumeLoopEnabled);
            instrumentHeaderStream[offset++] = XMUtils.GetVolumePanningType(instrumentData.PanningEnabled, instrumentData.PanningSustainEnabled, instrumentData.PanningLoopEnabled);

            offset = 239;
            Utility.PutInt2InByteArray(instrumentData.VolumeFadeOut, instrumentHeaderStream, offset);

            return instrumentHeaderStream;
        }

        private byte[] GetAllPatternsData(PatternData[] patternsData, InstrumentData[] instruments, int numChannels, int numMasterTrackColumns)
        {
            MemoryStream totalPatternDataStream = new MemoryStream();

            for (int i = 0; i < patternsData.Length; i++)
            {
                OnReportProgress(new EventReportProgressArgs(String.Format("Processing pattern {0}/{1}", (i + 1), patternsData.Length)));

                byte[] patternDataStream = GetPatternData(patternsData[i], instruments, numChannels, numMasterTrackColumns, i);
                byte[] patternHeaderStream = GetPatternHeaderData(patternDataStream.Length, patternsData[i].NumRows);

                totalPatternDataStream.Write(patternHeaderStream, 0, patternHeaderStream.Length);
                totalPatternDataStream.Write(patternDataStream, 0, patternDataStream.Length);
            }

            return totalPatternDataStream.ToArray();
        }

        private byte[] GetPatternHeaderData(int patternDataSize, int numRows)
        {
            int patternHeaderLength = 9;
            byte[] patternHeader = new byte[patternHeaderLength];
            patternHeader[0] = (byte)patternHeaderLength;
            patternHeader[4] = 0;
            Utility.PutInt2InByteArray(numRows, patternHeader, 5);
            Utility.PutInt2InByteArray(patternDataSize, patternHeader, 7);
            return patternHeader;
        }

        private byte[] GetPatternData(PatternData patternData, InstrumentData[] instruments, int numChannels, int numMasterTrackColumns, int patternIndex)
        {
            const byte noteBit = 1;
            const byte instrumentBit = 2;
            const byte volumeColBit = 4;
            const byte effectTypeBit = 8;
            const byte effectParamBit = 16;
            const byte emptyBit = 128;
            const byte allValuesFilledBit = (byte)(noteBit + instrumentBit + volumeColBit + effectTypeBit + effectParamBit + emptyBit);

            MemoryStream patternDataStream = new MemoryStream();
            System.Collections.Generic.Dictionary<int, SampleData?> playingSamplesMap = new System.Collections.Generic.Dictionary<int, SampleData?>();

            byte[] masterTrackCommand = new byte[2];
            bool isMasterTrackCommandUsed = false;

            const int maxMasterTrackColumnToParse = 1;
            int numMasterTrackColumnsToParse = Math.Min(maxMasterTrackColumnToParse, numMasterTrackColumns);

            int currentMasterTrackIndex = 0;
            int masterTrackIndexLimitForCurrentRow = 0;

            for (int i = 0; i < patternData.TracksLineData.Length; i++)
            {
                int currentRow = i / numChannels;
                int currentChannel = (i % numChannels) + 1;

                try
                {
                    xmUtils.ComputeTickPerRowForCurrentLine(patternData.TracksLineData, i, numChannels);

                    if (currentChannel == 1)
                    {
                        if (isMasterTrackCommandUsed)
                        {
                            OnReportProgress(new EventReportProgressArgs("Some MasterTrack commands were discarded due to full effect columns", MsgType.WARNING));
                        }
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
                                masterTrackCommand = xmUtils.GetCommandsFromMasterTrack(masterTrackLineData.EffectNumber, masterTrackLineData.EffectValue, false);
                                if (masterTrackCommand[0] + masterTrackCommand[1] > 0)
                                {
                                    isMasterTrackCommandUsed = true;
                                }
                            }
                        }
                        currentMasterTrackIndex++;
                    }

                    TrackLineData trackLineData = patternData.TracksLineData[i];

                    if (trackLineData.IsSet || isMasterTrackCommandUsed)
                    {
                        byte compressionValue = emptyBit;
                        byte xmNote = 0;
                        byte xmInstrument = 0;
                        byte xmVolume = 0;
                        byte xmEffectNumber = 0;
                        byte xmEffectValue = 0;

                        bool isEffectCommandUsed = false;
                        bool isVolumeCommandUsed = false;
                        bool isPanningCommandUsed = false;

                        if (trackLineData.Note != null)
                        {
                            try
                            {
                                xmNote = XMUtils.GetXMNote(trackLineData.Note);
                                compressionValue |= noteBit;
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs(string.Format("Failed parsing Note '{0}'", trackLineData.Note), e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (trackLineData.Instrument != null)
                        {
                            short instParsed;
                            if (short.TryParse(trackLineData.Instrument, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out instParsed))
                            {
                                xmInstrument = (byte)(instParsed + 1);
                                compressionValue |= instrumentBit;

                                if (xmNote != 0)
                                {
                                    int xmSample = xmUtils.GetPlayedSampleFromKeymap(xmNote, xmInstrument);
                                    if (xmInstrument - 1 < instruments.Length && instruments[xmInstrument - 1].Samples.Length > xmSample)
                                    {
                                        playingSamplesMap[currentChannel] = instruments[xmInstrument - 1].Samples[xmSample];
                                    }
                                }
                            }
                        }

                        SampleData? currentlyPlayingSample = playingSamplesMap.ContainsKey(currentChannel) ? playingSamplesMap[currentChannel] : null;
                        float sampleVolume = currentlyPlayingSample.HasValue ? currentlyPlayingSample.Value.Volume : 1.0f;

                        if (trackLineData.EffectNumber != null)
                        {
                            try
                            {
                                byte[] values = xmUtils.GetXMEffect(trackLineData.EffectNumber, trackLineData.EffectValue, xmNote, xmInstrument);
                                if ((values[0] + values[1]) > 0)
                                {
                                    isEffectCommandUsed = true;
                                    xmEffectNumber = values[0];
                                    xmEffectValue = values[1];
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs(string.Format("Error translating Effect {0}{1}", trackLineData.EffectNumber, trackLineData.EffectValue), e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (trackLineData.Volume != null)
                        {
                            try
                            {
                                xmVolume = xmUtils.GetVolumeColumnEffectFromVolume(trackLineData.Volume);
                                isVolumeCommandUsed = xmVolume > 0;

                                if (!isVolumeCommandUsed && !isEffectCommandUsed)
                                {
                                    byte[] values = xmUtils.TransposeVolumeToCommandEffect(trackLineData.Volume);
                                    if ((values[0] + values[1]) > 0)
                                    {
                                        isEffectCommandUsed = true;
                                        xmEffectNumber = values[0];
                                        xmEffectValue = values[1];
                                    }
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs(string.Format("Error processing Volume column '{0}'", trackLineData.Volume), e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        // Delay 列移植
                        if (trackLineData.Delay != null && !isEffectCommandUsed)
                        {
                            try
                            {
                                byte[] values = xmUtils.TransposeDelayToCommandEffect(trackLineData.Delay);
                                isEffectCommandUsed = true;
                                xmEffectNumber = values[0];
                                xmEffectValue = values[1];
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs("Error transposing Delay command", e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        // Panning 列移植
                        if (trackLineData.Panning != null)
                        {
                            try
                            {
                                if (!isVolumeCommandUsed)
                                {
                                    xmVolume = xmUtils.GetVolumeColumnEffectFromPanning(trackLineData.Panning);
                                    isPanningCommandUsed = xmVolume > 0;
                                }
                                if (!isPanningCommandUsed && !isEffectCommandUsed)
                                {
                                    byte[] values = xmUtils.TransposePanningToCommandEffect(trackLineData.Panning);
                                    if ((values[0] + values[1]) > 0)
                                    {
                                        isEffectCommandUsed = true;
                                        xmEffectNumber = values[0];
                                        xmEffectValue = values[1];
                                    }
                                }
                            }
                            catch (Exception e)
                            {
                                OnReportProgress(new EventReportProgressArgs("Error transposing Panning command", e, patternIndex, currentRow, currentChannel));
                            }
                        }

                        if (isMasterTrackCommandUsed && !isEffectCommandUsed)
                        {
                            isEffectCommandUsed = true;
                            xmEffectNumber = masterTrackCommand[0];
                            xmEffectValue = masterTrackCommand[1];
                            isMasterTrackCommandUsed = false;
                        }

                        if (isPanningCommandUsed || isVolumeCommandUsed) compressionValue |= volumeColBit;
                        if (xmEffectNumber > 0) compressionValue |= effectTypeBit;
                        if (xmEffectValue > 0) compressionValue |= effectParamBit;

                        // 记录转换后数据至快照中供 JSON 差分
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i] = new TrackLineData
                        {
                            IsSet = true,
                            Row = currentRow,
                            Track = currentChannel,
                            Note = xmNote > 0 ? xmNote.ToString(CultureInfo.InvariantCulture) : null,
                            Instrument = xmInstrument > 0 ? xmInstrument.ToString("X2") : null,
                            Volume = xmVolume > 0 ? xmVolume.ToString("X2") : null,
                            EffectNumber = xmEffectNumber > 0 ? xmEffectNumber.ToString("X2") : null,
                            EffectValue = xmEffectValue > 0 ? xmEffectValue.ToString("X2") : null
                        };

                        if (compressionValue != allValuesFilledBit)
                        {
                            patternDataStream.WriteByte(compressionValue);
                        }
                        if ((compressionValue & 0x1) > 0) patternDataStream.WriteByte(xmNote);
                        if ((compressionValue & 0x2) > 0) patternDataStream.WriteByte(xmInstrument);
                        if ((compressionValue & 0x4) > 0) patternDataStream.WriteByte(xmVolume);
                        if ((compressionValue & 0x8) > 0) patternDataStream.WriteByte(xmEffectNumber);
                        if ((compressionValue & 0x10) > 0) patternDataStream.WriteByte(xmEffectValue);
                    }
                    else
                    {
                        patternDataStream.WriteByte(emptyBit);
                    }
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs("Critical error encoding track cell, skipping cell.", ex, patternIndex, currentRow, currentChannel));
                    patternDataStream.WriteByte(emptyBit);
                }
            }

            return patternDataStream.ToArray();
        }
    }
}
