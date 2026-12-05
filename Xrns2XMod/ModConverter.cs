using System;
using System.IO;
using Un4seen.Bass;
using System.Linq;

namespace Xrns2XMod
{
    public class ModConverter : IConverter
    {
        private ModUtils modUtils;
        private XrnsManager xrnsManager;

        public ModSettings Settings { get; set; }
        public event ProgressHandler EventProgress;

        public SongData ConvertedSongData { get; private set; }

        protected virtual void OnReportProgress(EventReportProgressArgs e)
        {
            EventProgress?.Invoke(this, e);
        }

        public ModConverter(string srcFileName)
        {
            xrnsManager = new XrnsManager(srcFileName);
        }

        private void Init(SongData songData)
        {
            const int initialTickPerRow = 6;
            modUtils = new ModUtils(songData, initialTickPerRow, Settings.ForceProTrackerCompatibility, Settings.PortamentoLossThreshold, Settings.NtscMode);
            
            // 初始化 ConvertedSongData，用于记录转换后的真实数据状态
            ConvertedSongData = CloneSongData(songData);
        }

        private SongData CloneSongData(SongData source)
        {
            SongData clone = source;
            if (source.Instruments != null)
            {
                clone.Instruments = source.Instruments.Select(inst => new InstrumentData
                {
                    Name = inst.Name,
                    KeyMap = inst.KeyMap != null ? (int[])inst.KeyMap.Clone() : null,
                    Samples = inst.Samples != null ? inst.Samples.Select(s => s).ToArray() : new SampleData[0]
                }).ToArray();
            }

            if (source.Patterns != null)
            {
                clone.Patterns = source.Patterns.Select(p => new PatternData
                {
                    NumRows = p.NumRows,
                    TracksLineData = p.TracksLineData != null ? (TrackLineData[])p.TracksLineData.Clone() : null,
                    MasterTrackLineData = p.MasterTrackLineData != null ? (MasterTrackLineData[])p.MasterTrackLineData.Clone() : null
                }).ToArray();
            }
            return clone;
        }

        const int maxInstruments = 31;
        const int minChannels = 4;

        public byte[] Convert(SongData songData)
        {
            if (songData.NumChannels < minChannels)
            {
                OnReportProgress(new EventReportProgressArgs($"MOD格式要求至少4通道，当前通道数: {songData.NumChannels}", MsgType.ERROR));
                return null;
            }

            MemoryStream songDataStream = new MemoryStream();
            Init(songData);

            byte[] songNameData = GetModNameData(songData.Name);
            byte[] samplesData = GetAllSamplesData(songData.Instruments);
            byte[] songLenData = GetSongLengthData(songData.PatternOrderTable.Length);
            byte[] patternSequences = GetPatternSequenceData(songData.PatternOrderTable);
            byte[] channelsData = GetChannelsNumData(songData.NumChannels);
            byte[] patternsData = GetAllPatternsData(songData.Patterns, songData.Instruments, songData.NumChannels, songData.NumMasterTracksColumns, patternSequences);

            songDataStream.Write(songNameData, 0, songNameData.Length);
            songDataStream.Write(samplesData, 0, 930);
            songDataStream.Write(songLenData, 0, songLenData.Length);
            songDataStream.Write(patternSequences, 0, patternSequences.Length);
            songDataStream.Write(channelsData, 0, channelsData.Length);
            songDataStream.Write(patternsData, 0, patternsData.Length);
            songDataStream.Write(samplesData, 930, samplesData.Length - 930);

            return songDataStream.ToArray();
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
                OnReportProgress(new EventReportProgressArgs($"处理采样 [{ci + 1}/{totalInstruments}] - {instruments[ci].Name}"));
                byte[] sampleData = new byte[0];

                if (instruments[ci].Samples.Length > 0)
                {
                    try
                    {
                        SampleStreamInfo originalSample = xrnsManager.GetSampleStreamInfo(ci, 0);
                        if (originalSample.Format != FORMAT.NONE)
                        {
                            int handle = BassWrapper.GetBassStream(originalSample);
                            BASS_CHANNELINFO bassChannelInfo = BassWrapper.GetBassChannelInfo(handle);
                            int origres = bassChannelInfo.origres == 0 ? 8 : bassChannelInfo.origres;
                            long sampleLength = Bass.BASS_ChannelGetLength(handle);

                            int sampleRate = 8363;
                            string freqFromIniStr = instruments[ci].Samples[0].SampleFreq;
                            if (string.Equals(freqFromIniStr, "High", StringComparison.OrdinalIgnoreCase))
                                sampleRate = (int)Math.Round(SysFreq / (ModUtils.PeriodsRange[ModUtils.NOTE_VALUE_C3] * 2));
                            else if (string.Equals(freqFromIniStr, "Max", StringComparison.OrdinalIgnoreCase) || string.Equals(freqFromIniStr, "Maximum", StringComparison.OrdinalIgnoreCase))
                                sampleRate = (int)Math.Round(SysFreq / (ModUtils.PeriodsRange[noteIndexMax] * 2));
                            else if (int.TryParse(freqFromIniStr, out int customFreq) && customFreq > 0)
                                sampleRate = customFreq;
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

                            // 更新 ConvertedSongData 状态
                            if (ConvertedSongData.Instruments[ci].Samples.Length > 0)
                            {
                                ConvertedSongData.Instruments[ci].Samples[0].SampleFreq = sampleRate.ToString();
                            }

                            if (stream.Length > maxSampleLengthMOD)
                            {
                                OnReportProgress(new EventReportProgressArgs(
                                    $"采样 [{ci + 1}] 长度超限: {stream.Length} > {maxSampleLengthMOD}。执行截断以保证兼容性。", 
                                    MsgType.WARNING));
                                sampleData = new byte[maxSampleLengthMOD];
                                stream.Seek(0, SeekOrigin.Begin);
                                stream.Read(sampleData, 0, maxSampleLengthMOD);
                            }
                            else
                            {
                                sampleData = Utility.GetBytesFromStream(stream, stream.Length);
                            }
                            stream.Close();
                        }
                    }
                    catch (Exception ex)
                    {
                        OnReportProgress(new EventReportProgressArgs($"采样 [{ci + 1}] 转换发生严重异常，已跳过并置空: {ex.Message}", MsgType.ERROR, ex));
                        sampleData = new byte[0];
                    }

                    // 写入采样头信息
                    Array.Copy(Utility.GetBytesFromString(instruments[ci].Name, 22), 0, sampleInfo, offset, 22);
                    offset += 22;
                    Utility.PutInt2InByteArray(sampleData.Length / 2, true, sampleInfo, offset);
                    offset += 2;
                    sampleInfo[offset++] = (byte)((modUtils.GetSampleFineTune(ci) >> 4) & 0x0F);
                    sampleInfo[offset++] = instruments[ci].Samples[0].DefaultVolume;

                    if (sampleData.Length > 0 && !string.Equals(instruments[ci].Samples[0].LoopMode, "Off", StringComparison.OrdinalIgnoreCase))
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
            byte[] data = new byte[128];
            Array.Copy(patternOrderTable, 0, data, 0, Math.Min(patternOrderTable.Length, 128));
            return data;
        }

        private byte[] GetAllPatternsData(PatternData[] patternsData, InstrumentData[] instruments, int numChannels, int numMasterTrackColumns, byte[] patternSequences)
        {
            int maxPatternNumberToStore = patternSequences.Max(v => (int)v);
            MemoryStream patternsStreamData = new MemoryStream();
            byte[] distinctPatternSequences = patternSequences.Distinct().ToArray();

            for (int i = 0; i < distinctPatternSequences.Length; i++)
            {
                int currentPattern = distinctPatternSequences[i];
                if (currentPattern >= patternsData.Length) continue;

                OnReportProgress(new EventReportProgressArgs($"转换 Pattern [{currentPattern}/{maxPatternNumberToStore}]"));
                byte[] data = GetPatternData(patternsData[currentPattern], currentPattern, numChannels, numMasterTrackColumns);
                patternsStreamData.Seek(data.Length * currentPattern, SeekOrigin.Begin);
                patternsStreamData.Write(data, 0, data.Length);
            }

            return patternsStreamData.ToArray();
        }

        private byte[] GetPatternData(PatternData patternData, int patternIndex, int numChannels, int numMasterTrackColumns)
        {
            const int numRows4Pattern = 64;
            const int totalData4EachTrackLine = 4;
            byte[] data = new byte[numRows4Pattern * totalData4EachTrackLine * numChannels];
            int cyclesToDo = Math.Min(patternData.NumRows * numChannels, numRows4Pattern * numChannels);

            for (int i = 0; i < cyclesToDo; i++)
            {
                int currentRow = i / numChannels;
                int currentChannel = (i % numChannels) + 1;
                int offset = i * totalData4EachTrackLine;

                try
                {
                    modUtils.ComputeTickPerRowForCurrentLine(patternData.TracksLineData, i, numChannels);
                }
                catch (Exception ex)
                {
                    OnReportProgress(new EventReportProgressArgs("计算 TickPerRow 发生异常", patternIndex, currentRow, currentChannel, ex));
                }

                TrackLineData trackLineData = patternData.TracksLineData[i];
                int sampleNumber = 0;
                int period = 0;
                int effectNum = 0;
                int effectVal = 0;

                if (trackLineData.IsSet)
                {
                    // 1. Instrument
                    if (!string.IsNullOrEmpty(trackLineData.Instrument))
                    {
                        if (short.TryParse(trackLineData.Instrument, System.Globalization.NumberStyles.HexNumber, null, out short parsedInst))
                        {
                            sampleNumber = parsedInst + 1;
                        }
                        else
                        {
                            OnReportProgress(new EventReportProgressArgs($"Instrument 非法字符: '{trackLineData.Instrument}'", patternIndex, currentRow, currentChannel));
                        }
                    }

                    // 2. Note
                    if (!string.IsNullOrEmpty(trackLineData.Note))
                    {
                        try
                        {
                            bool isTonePorta = modUtils.IsTonePortamentoTriggered(trackLineData.EffectNumber, trackLineData.Volume, trackLineData.Panning);
                            period = modUtils.GetModNote(trackLineData.Note, sampleNumber - 1, currentChannel - 1, isTonePorta);
                        }
                        catch (Exception ex)
                        {
                            period = 0; // 发生音高越界或非法时清零，确保后续能够继续播放
                            OnReportProgress(new EventReportProgressArgs($"Note 转换跳过: '{trackLineData.Note}', 原因: {ex.Message}", patternIndex, currentRow, currentChannel, ex));
                        }
                    }

                    // 3. Effects / Volume 翻译
                    try
                    {
                        if (!string.IsNullOrEmpty(trackLineData.EffectNumber))
                        {
                            byte[] values = modUtils.GetModEffect(trackLineData.EffectNumber, trackLineData.EffectValue, sampleNumber, currentChannel - 1, period != 0);
                            effectNum = values[0];
                            effectVal = values[1];
                        }
                        else if (!string.IsNullOrEmpty(trackLineData.Volume))
                        {
                            byte[] values = modUtils.TransposeVolumeToCommandEffect(trackLineData.Volume, sampleNumber, currentChannel - 1, period != 0);
                            effectNum = values[0];
                            effectVal = values[1];
                        }
                    }
                    catch (Exception ex)
                    {
                        effectNum = 0;
                        effectVal = 0;
                        OnReportProgress(new EventReportProgressArgs($"效果器指令翻译失败，已忽略: {ex.Message}", patternIndex, currentRow, currentChannel, ex));
                    }
                }

                // 同步记录至 ConvertedSongData 用于 Diff 比对
                if (ConvertedSongData.Patterns != null && 
                    patternIndex < ConvertedSongData.Patterns.Length && 
                    ConvertedSongData.Patterns[patternIndex].TracksLineData != null && 
                    i < ConvertedSongData.Patterns[patternIndex].TracksLineData.Length)
                {
                    ConvertedSongData.Patterns[patternIndex].TracksLineData[i].Note = period > 0 ? period.ToString() : null;
                    ConvertedSongData.Patterns[patternIndex].TracksLineData[i].Instrument = sampleNumber > 0 ? sampleNumber.ToString("X2") : null;
                    ConvertedSongData.Patterns[patternIndex].TracksLineData[i].EffectNumber = effectNum.ToString("X1");
                    ConvertedSongData.Patterns[patternIndex].TracksLineData[i].EffectValue = effectVal.ToString("X2");
                }

                data[offset] = (byte)((sampleNumber & 0xF0) | ((period & 0x0F00) >> 8));
                data[offset + 1] = (byte)(period & 0xFF);
                data[offset + 2] = (byte)(((sampleNumber & 0x0F) << 4) | (effectNum & 0x0F));
                data[offset + 3] = (byte)effectVal;
            }

            return data;
        }

        private byte[] GetChannelsNumData(int numChannels)
        {
            string channelTag = numChannels == 4 ? "M.K." : $"{numChannels}CHN";
            byte[] data = new byte[4];
            Array.Copy(Utility.GetBytesFromString(channelTag, 4), 0, data, 0, 4);
            return data;
        }
    }
}
