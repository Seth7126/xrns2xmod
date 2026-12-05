/*
This file is part of Xrns2XMod.

    Xrns2XMod is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Xrns2XMod is distributed in the hope that it will be useful,
    but WITHANY WARRANTY; witheven the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Xrns2XMod.  If not, see <http://www.gnu.org/licenses/>.
*/

using System;
using System.IO;
using System.Linq;
using Un4seen.Bass;
using Xrns2XMod.Properties;

namespace Xrns2XMod
{
    public class XMConverter : IConverter
    {
        private XMUtils xmUtils;
        private XrnsManager xrnsManager;

        public XmSettings Settings { get; set; }

        public event ProgressHandler EventProgress;

        public SongData ConvertedSongData { get; private set; }

        protected virtual void OnReportProgress(EventReportProgressArgs e)
        {
            if (EventProgress != null)
            {
                EventProgress(this, e);
            }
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

            ConvertedSongData = CloneSongData(songData);

            byte[] xmHeader = this.GetXMHeaderData(songData, ticksPerRow);
            byte[] instruments = this.GetAllInstrumentsData(songData.Instruments);
            byte[] patterns = this.GetAllPatternsData(songData.Patterns, songData.Instruments, songData.NumChannels, songData.NumMasterTracksColumns);

            songDataStream.Write(xmHeader, 0, xmHeader.Length);
            songDataStream.Write(patterns, 0, patterns.Length);
            songDataStream.Write(instruments, 0, instruments.Length);

            return songDataStream.ToArray();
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
                    VolumeEnabled = inst.VolumeEnabled,
                    EnvVolumePoints = inst.EnvVolumePoints != null ? (string[])inst.EnvVolumePoints.Clone() : null,
                    VolumeFadeOut = inst.VolumeFadeOut,
                    VolumeSustainPoint = inst.VolumeSustainPoint,
                    VolumeLoopStart = inst.VolumeLoopStart,
                    VolumeLoopEnd = inst.VolumeLoopEnd,
                    VolumeSustainEnabled = inst.VolumeSustainEnabled,
                    VolumeLoopEnabled = inst.VolumeLoopEnabled,
                    PanningEnabled = inst.PanningEnabled,
                    EnvPanningPoints = inst.EnvPanningPoints != null ? (string[])inst.EnvPanningPoints.Clone() : null,
                    PanningSustainPoint = inst.PanningSustainPoint,
                    PanningLoopStart = inst.PanningLoopStart,
                    PanningLoopEnd = inst.PanningLoopEnd,
                    PanningSustainEnabled = inst.PanningSustainEnabled,
                    PanningLoopEnabled = inst.PanningLoopEnabled,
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

        public byte[] GetXMHeaderData(SongData songData, int ticksPerRow)
        {
            OnReportProgress(new EventReportProgressArgs("Processing XM Header"));

            const int xmHeaderSize = 80 + 256;
            byte[] headerStream = new byte[xmHeaderSize];
            const string progName = "Xrns2XMod";
            const string idText = "Extended Module: ";
            string trackerName = progName;
            trackerName = trackerName.Length > 20 ? trackerName.Substring(0, 20) : trackerName;

            const int headerSize = 80 - 60 + 256;
            const byte flags = 1;
            int restartPosition = songData.RestartPosition;

            int offset = 0;
            Array.Copy(Utility.GetBytesFromString(idText, 17), 0, headerStream, offset, 17);
            offset = 17;
            Array.Copy(Utility.GetBytesFromString(songData.Name, 20), 0, headerStream, offset, 20);
            offset = 37;
            headerStream[offset] = 0x1A;
            offset = 38;
            Array.Copy(Utility.GetBytesFromString(trackerName, 20), 0, headerStream, offset, 20);
            offset = 58;
            headerStream[offset++] = 4;
            headerStream[offset] = 1;
            offset = 60;
            Utility.PutInt4InByteArray(headerSize, headerStream, offset);
            offset = 64;
            Utility.PutInt2InByteArray(songData.PatternOrderTable.Length, headerStream, offset);
            offset = 66;
            Utility.PutInt2InByteArray(restartPosition, headerStream, offset);
            offset = 68;
            Utility.PutInt2InByteArray(songData.NumChannels, headerStream, offset);
            offset = 70;
            Utility.PutInt2InByteArray(songData.Patterns.Length, headerStream, offset);
            offset = 72;
            Utility.PutInt2InByteArray(songData.Instruments.Length, headerStream, offset);
            offset = 74;
            headerStream[offset] = flags;
            offset = 76;
            Utility.PutInt2InByteArray(ticksPerRow, headerStream, offset);
            offset = 78;
            Utility.PutInt2InByteArray(Settings.Tempo, headerStream, offset);
            offset = 80;
            Array.Copy(songData.PatternOrderTable, 0, headerStream, offset, songData.PatternOrderTable.Length);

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
                                OnReportProgress(new EventReportProgressArgs(String.Format("Ramping sample volume to value {0}", instrumentsData[ci].Samples[si].Volume)));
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

                            if (ConvertedSongData.Instruments != null && ci < ConvertedSongData.Instruments.Length &&
                                ConvertedSongData.Instruments[ci].Samples != null && si < ConvertedSongData.Instruments[ci].Samples.Length)
                            {
                                ConvertedSongData.Instruments[ci].Samples[si].SampleFreq = sampleRate.ToString();
                                ConvertedSongData.Instruments[ci].Samples[si].RelNoteNumber = (sbyte)baseNote;
                                ConvertedSongData.Instruments[ci].Samples[si].FineTune = (sbyte)fineTune;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        OnReportProgress(new EventReportProgressArgs(String.Format("Instrument {0}, Sample {1} processing error: {2}", ci + 1, si + 1, e.Message), MsgType.ERROR));
                        encodedSample[si] = null;
                        sampleLength = 0;
                    }

                    byte[] sampleHeaderBuffer = GetSampleHeaderData(instrumentsData[ci].Samples[si], baseNote, fineTune, sampleLength, bps, chans, sampleRate);
                    outputStream.Write(sampleHeaderBuffer, 0, sampleHeaderBuffer.Length);
                }

                for (int si = 0; si < encodedSample.Length; si++)
                {
                    if (encodedSample[si] != null)
                    {
                        encodedSample[si].Seek(0, SeekOrigin.Begin);
                        byte[] encodedSampleBuffer = Utility.GetBytesFromStream(encodedSample[si], encodedSample[si].Length);
                        outputStream.Write(encodedSampleBuffer, 0, encodedSampleBuffer.Length);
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

            writer.Seek(0, SeekOrigin.Begin);
            writer.Write(Utility.MakeByte4FromInt(sampleLen));
            writer.Seek(4, SeekOrigin.Begin);
            writer.Write(Utility.MakeByte4FromInt(XMUtils.GetSampleLoopValue(sampleData.LoopStart, bitsPerSample, isStereo)));
            writer.Seek(8, SeekOrigin.Begin);
            writer.Write(Utility.MakeByte4FromInt(XMUtils.GetSampleLoopValue((sampleData.LoopEnd - sampleData.LoopStart), bitsPerSample, isStereo)));
            writer.Seek(12, SeekOrigin.Begin);
            writer.Write((byte)sampleData.DefaultVolume);
            writer.Seek(13, SeekOrigin.Begin);
            writer.Write((sbyte)fineTune);
            writer.Seek(14, SeekOrigin.Begin);

            byte loopMode = XMUtils.GetSampleLoopMode(sampleData.LoopMode);
            byte type = (byte)(loopMode + bitsPerSample + (isStereo ? 0x20 : 0));
            writer.Write(type);

            writer.Seek(15, SeekOrigin.Begin);
            writer.Write(XMUtils.GetPanning(sampleData.Panning));
            writer.Seek(16, SeekOrigin.Begin);
            writer.Write((sbyte)baseNote);
            writer.Seek(17, SeekOrigin.Begin);
            writer.Write(deltaPackedSample);
            writer.Seek(18, SeekOrigin.Begin);
            writer.Write(Utility.GetBytesFromString(sampleData.Name, maxNameLen));

            writer.Seek(0, SeekOrigin.Begin);
            return Utility.GetBytesFromStream(stream, stream.Length);
        }

        private byte[] GetInstrumentHeaderData(InstrumentData instrumentData)
        {
            const int instrumentSize = 0x107;
            const int instrumentNameLen = 22;
            const byte instrumentType = 0;
            int numberOfSamples = instrumentData.Samples.Length;
            byte[] instrumentHeaderStream = new byte[instrumentSize];

            int offset = 0;
            Utility.PutInt4InByteArray(instrumentSize, instrumentHeaderStream, offset);
            offset = 4;
            Array.Copy(Utility.GetBytesFromString(instrumentData.Name, instrumentNameLen), 0, instrumentHeaderStream, offset, instrumentNameLen);
            offset = 26;
            instrumentHeaderStream[offset] = instrumentType;
            offset = 27;
            Utility.PutInt2InByteArray(numberOfSamples, instrumentHeaderStream, offset);

            if (numberOfSamples > 0)
            {
                const int sampleHeaderSize = 0x28;
                offset = 29;
                Utility.PutInt4InByteArray(sampleHeaderSize, instrumentHeaderStream, offset);
            }

            offset = 33;
            for (int i = 0; i < 96; i++)
            {
                instrumentHeaderStream[offset++] = (byte)instrumentData.KeyMap[i];
            }

            const int maxEnvPoints = 12;
            offset = 129;
            byte[] envVolumePoints = XMUtils.GetEnvelopePointsValue(instrumentData.EnvVolumePoints,
                instrumentData.VolumeSustainPoint, instrumentData.VolumeLoopStart, instrumentData.VolumeLoopEnd,
                instrumentData.VolumeSustainEnabled, instrumentData.VolumeLoopEnabled);

            int totalEnvVolumePoints = envVolumePoints.Length / 4;
            if (totalEnvVolumePoints > maxEnvPoints)
            {
                totalEnvVolumePoints = maxEnvPoints;
            }
            Array.Copy(envVolumePoints, 0, instrumentHeaderStream, offset, totalEnvVolumePoints * 4);

            offset = 177;
            byte[] envPanningPoints = XMUtils.GetEnvelopePointsValue(instrumentData.EnvPanningPoints,
                instrumentData.PanningSustainPoint, instrumentData.PanningLoopStart, instrumentData.PanningLoopEnd,
                instrumentData.PanningSustainEnabled, instrumentData.PanningLoopEnabled);

            int totalEnvPanningPoints = envPanningPoints.Length / 4;
            if (totalEnvPanningPoints > maxEnvPoints)
            {
                totalEnvPanningPoints = maxEnvPoints;
            }
            Array.Copy(envPanningPoints, 0, instrumentHeaderStream, offset, totalEnvPanningPoints * 4);

            offset = 225;
            instrumentHeaderStream[offset++] = (byte)totalEnvVolumePoints;
            instrumentHeaderStream[offset++] = (byte)totalEnvPanningPoints;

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
                byte[] patternDataStream = GetPatternData(patternsData[i], i, instruments, numChannels, numMasterTrackColumns);
                byte[] patternHeaderStream = GetPatternHeaderData(patternDataStream.Length, patternsData[i].NumRows);

                totalPatternDataStream.Write(patternHeaderStream, 0, patternHeaderStream.Length);
                totalPatternDataStream.Write(patternDataStream, 0, patternDataStream.Length);
            }

            return totalPatternDataStream.ToArray();
        }

        private byte[] GetPatternHeaderData(int patternDataSize, int numRows)
        {
            const int patternHeaderLength = 9;
            const byte packingType = 0;
            byte[] patternHeader = new byte[patternHeaderLength];

            patternHeader[0] = (byte)patternHeaderLength;
            patternHeader[4] = packingType;
            Utility.PutInt2InByteArray(numRows, patternHeader, 5);
            Utility.PutInt2InByteArray(patternDataSize, patternHeader, 7);

            return patternHeader;
        }

        private byte[] GetPatternData(PatternData patternData, int patternIndex, InstrumentData[] instruments, int numChannels, int numMasterTrackColumns)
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
            int numMasterTrackColumnsToParse = maxMasterTrackColumnToParse;

            if (numMasterTrackColumnsToParse > numMasterTrackColumns)
            {
                numMasterTrackColumnsToParse = numMasterTrackColumns;
            }

            const bool parseOnlyGlobalVolumeFromMT = false;
            int currentMasterTrackIndex = 0;
            int masterTrackIndexLimitForCurrentRow = 0;

            for (int i = 0; i < patternData.TracksLineData.Length; i++)
            {
                xmUtils.ComputeTickPerRowForCurrentLine(patternData.TracksLineData, i, numChannels);

                int currentRow = i / numChannels;
                int currentChannel = (i % numChannels) + 1;

                if (currentChannel == 1)
                {
                    if (isMasterTrackCommandUsed)
                    {
                        string errorMessage = string.Format("row {0}, channel {1}: Some MasterTrack command were not used due to missing free command effects slots", currentRow, currentChannel);
                        OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                    }
                    isMasterTrackCommandUsed = false;
                    currentMasterTrackIndex = currentRow * numMasterTrackColumns;
                    masterTrackIndexLimitForCurrentRow = currentMasterTrackIndex + numMasterTrackColumnsToParse;
                }

                while (currentMasterTrackIndex < masterTrackIndexLimitForCurrentRow && !isMasterTrackCommandUsed)
                {
                    MasterTrackLineData masterTrackLineData = patternData.MasterTrackLineData[currentMasterTrackIndex];
                    if (masterTrackLineData.IsSet)
                    {
                        masterTrackCommand = xmUtils.GetCommandsFromMasterTrack(masterTrackLineData.EffectNumber, masterTrackLineData.EffectValue, parseOnlyGlobalVolumeFromMT);
                        if (masterTrackCommand[0] + masterTrackCommand[1] > 0)
                        {
                            isMasterTrackCommandUsed = true;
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
                            compressionValue = (byte)(compressionValue + noteBit);
                        }
                        catch (Exception e)
                        {
                            xmNote = 0;
                            string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

                    if (trackLineData.Instrument != null)
                    {
                        if (short.TryParse(trackLineData.Instrument, System.Globalization.NumberStyles.HexNumber, null, out short parsedInst))
                        {
                            compressionValue = (byte)(compressionValue + instrumentBit);
                            xmInstrument = (byte)(parsedInst + 1);
                            if (xmNote != 0)
                            {
                                int xmSample = xmUtils.GetPlayedSampleFromKeymap(xmNote, xmInstrument);
                                if (instruments[xmInstrument - 1].Samples.Length > xmSample)
                                {
                                    playingSamplesMap[currentChannel] = instruments[xmInstrument - 1].Samples[xmSample];
                                }
                            }
                        }
                        else
                        {
                            string errorMessage = string.Format("row {0}, channel {1}: Invalid instrument index '{2}'", currentRow, currentChannel, trackLineData.Instrument);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

                    SampleData? currentlyPlayingSample = null;
                    if (playingSamplesMap.ContainsKey(currentChannel))
                    {
                        currentlyPlayingSample = playingSamplesMap[currentChannel];
                    }

                    int sampleDefaultVolume = currentlyPlayingSample != null ? currentlyPlayingSample.Value.DefaultVolume : maxSampleVolume;
                    float sampleVolume = currentlyPlayingSample != null ? currentlyPlayingSample.Value.Volume : 1.0f;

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
                            string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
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
                            string errorMessage = string.Format("row {0}, channel {1}: Volume column parse error: {2}", currentRow, currentChannel, e.Message);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

                    if (Settings.VolumeScalingMode == VOLUME_SCALING_MODE.COLUMN)
                    {
                        bool sampleNeedsVolumeScaling = currentlyPlayingSample != null && currentlyPlayingSample.Value.Volume != 1.0f;
                        bool doesTriggerSample = trackLineData.Note != null && trackLineData.Instrument != null;

                        if (sampleNeedsVolumeScaling && isVolumeCommandUsed && XMExtras.IsVolumeSetOnVolumeColumn(xmVolume))
                        {
                            try
                            {
                                xmVolume = XMExtras.ScaleVolumeFromVolumeCommand(xmVolume, sampleVolume);
                            }
                            catch (Exception e)
                            {
                                string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                                OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                            }
                            sampleNeedsVolumeScaling = false;
                        }

                        if (sampleNeedsVolumeScaling && isEffectCommandUsed && XMExtras.IsVolumeSetOnEffectColumn(xmEffectNumber))
                        {
                            try
                            {
                                xmEffectValue = XMExtras.ScaleVolumeFromEffectCommand(xmEffectValue, sampleVolume);
                            }
                            catch (Exception e)
                            {
                                string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                                OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                            }
                            sampleNeedsVolumeScaling = false;
                        }

                        if (sampleNeedsVolumeScaling && doesTriggerSample)
                        {
                            sampleVolume *= (float)currentlyPlayingSample.Value.DefaultVolume / (float)maxSampleVolume;

                            if (!isVolumeCommandUsed)
                            {
                                try
                                {
                                    xmVolume = XMExtras.ScaleVolumeFromVolumeCommand(sampleVolume);
                                    isVolumeCommandUsed = true;
                                }
                                catch (Exception e)
                                {
                                    string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                                    OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                                }
                                sampleNeedsVolumeScaling = false;
                            }

                            if (sampleNeedsVolumeScaling && !isEffectCommandUsed)
                            {
                                byte[] values = new byte[2];
                                try
                                {
                                    values = XMExtras.ScaleVolumeFromEffectCommand(sampleVolume);
                                }
                                catch (Exception e)
                                {
                                    string errorMessage = string.Format("row {0}, channel {1}: {2}", currentRow, currentChannel, e.Message);
                                    OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                                }
                                if ((values[0] + values[1]) > 0)
                                {
                                    isEffectCommandUsed = true;
                                    xmEffectNumber = values[0];
                                    xmEffectValue = values[1];
                                }
                                sampleNeedsVolumeScaling = false;
                            }
                        }

                        if (sampleNeedsVolumeScaling)
                        {
                            string errorMessage = string.Format("row {0}, channel {1}: Cannot apply scaled volume for this channel due to missing free slots", currentRow, currentChannel);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

                    if (trackLineData.Delay != null)
                    {
                        if (!isEffectCommandUsed)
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
                                string errorMessage = string.Format("row {0}, channel {1}: Delay parse error: {2}", currentRow, currentChannel, e.Message);
                                OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                            }
                        }
                        else
                        {
                            string errorMessage = string.Format("row {0}, channel {1}: Cannot apply delay for this channel due to missing free slots", currentRow, currentChannel);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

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
                            string errorMessage = string.Format("row {0}, channel {1}: Panning parse error: {2}", currentRow, currentChannel, e.Message);
                            OnReportProgress(new EventReportProgressArgs(errorMessage, MsgType.ERROR));
                        }
                    }

                    if (isMasterTrackCommandUsed && !isEffectCommandUsed)
                    {
                        isEffectCommandUsed = true;
                        xmEffectNumber = masterTrackCommand[0];
                        xmEffectValue = masterTrackCommand[1];
                        isMasterTrackCommandUsed = false;
                    }

                    if (isPanningCommandUsed || isVolumeCommandUsed)
                    {
                        compressionValue = (byte)(compressionValue + volumeColBit);
                    }
                    if (xmEffectNumber > 0)
                    {
                        compressionValue = (byte)(compressionValue + effectTypeBit);
                    }
                    if (xmEffectValue > 0)
                    {
                        compressionValue = (byte)(compressionValue + effectParamBit);
                    }

                    if (ConvertedSongData.Patterns != null && patternIndex < ConvertedSongData.Patterns.Length &&
                        ConvertedSongData.Patterns[patternIndex].TracksLineData != null && i < ConvertedSongData.Patterns[patternIndex].TracksLineData.Length)
                    {
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i].Note = xmNote > 0 ? xmNote.ToString() : null;
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i].Instrument = xmInstrument > 0 ? xmInstrument.ToString("X2") : null;
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i].Volume = xmVolume > 0 ? xmVolume.ToString("X2") : null;
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i].EffectNumber = xmEffectNumber > 0 ? xmEffectNumber.ToString("X2") : null;
                        ConvertedSongData.Patterns[patternIndex].TracksLineData[i].EffectValue = xmEffectValue > 0 ? xmEffectValue.ToString("X2") : null;
                    }

                    if (compressionValue != allValuesFilledBit)
                    {
                        patternDataStream.WriteByte(compressionValue);
                    }
                    if ((compressionValue & 0x1) > 0)
                    {
                        patternDataStream.WriteByte(xmNote);
                    }
                    if (((compressionValue & 0x3) >> 1) > 0)
                    {
                        patternDataStream.WriteByte(xmInstrument);
                    }
                    if (((compressionValue & 0x7) >> 2) > 0)
                    {
                        patternDataStream.WriteByte(xmVolume);
                    }
                    if (((compressionValue & 0xf) >> 3) > 0)
                    {
                        patternDataStream.WriteByte(xmEffectNumber);
                    }
                    if (((compressionValue & 0x1f) >> 4) > 0)
                    {
                        patternDataStream.WriteByte(xmEffectValue);
                    }
                }
                else
                {
                    patternDataStream.WriteByte(emptyBit);
                }
            }

            return patternDataStream.ToArray();
        }
    }
}
