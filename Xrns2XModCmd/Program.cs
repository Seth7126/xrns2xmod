using NDesk.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Xrns2XMod;

namespace Xrns2XModCmd
{
    class Program
    {
        private static bool isRedirected = false;

        private static void PrintUsage(OptionSet p)
        {
            Console.WriteLine("usage:");
            Console.WriteLine("Xrns2XmodCmd.exe <input-file> [options]");
            Console.WriteLine("options:");
            p.WriteOptionDescriptions(Console.Out);
        }

        static int Main(string[] args)
        {
            int retcode = 0;
            isRedirected = Console.IsOutputRedirected;

            try
            {
                string destType = "xm";
                string ptmode = "H";
                bool ptNtsc = false;
                string volumeScalingMode = "S";
                string outputFile = string.Empty;
                string outputLog = null;
                string bassEmail = null;
                string bassCode = null;
                int portamentoLossThreshold = 2;
                int tempo = 0;
                int ticks = 0;

                var p = new OptionSet() {
                    { "t|type=", "the destination format type (xm|mod).", v => destType = v },
                    { "ptmode=", "ProTracker compatibility (affects only mod) (N(one)|S(oftware)|H(ardware)) (default: Hardware)", v => ptmode = v },
                    { "ntsc=", "ProTracker Region (affects only mod) (default: false)", v => ptNtsc = v == null || Boolean.Parse(v) == true },
                    { "volscal|volumescaling=", "volume scaling mode (N(one)|S(ample)|C(olumn))", v => volumeScalingMode = v },
                    { "tempo=", "the initial tempo value (affects only xm)", v => tempo = int.Parse(v) },
                    { "ticks=", "the initial ticks/row value (affects only xm)", v => ticks = int.Parse(v) },
                    { "portresh=", "Portamento threshold value (0-4, default: 2) (affects only mod)", (int v) => portamentoLossThreshold = v },
                    { "out=", "the <output-file>", v => outputFile = v },
                    { "log=", "the <output-log>", v => outputLog = v },
                    { "bass_email=", "bass registered email", v => bassEmail = v },
                    { "bass_code=", "bass registered code", v => bassCode = v }
                };

                List<string> extra;
                try
                {
                    extra = p.Parse(args);
                }
                catch (OptionException e)
                {
                    Console.WriteLine(e.ToString());
                    return -1;
                }

                if (args.Length < 1 || extra.Count != 1)
                {
                    PrintUsage(p);
                    return -1;
                }

                string inputFile = extra[0];
                if (!File.Exists(inputFile) || !Path.GetExtension(inputFile).Equals(".xrns", StringComparison.InvariantCultureIgnoreCase))
                {
                    throw new ApplicationException("A valid xrns input file must be specified");
                }

                if (string.IsNullOrEmpty(outputFile))
                    outputFile = inputFile.Substring(0, inputFile.Length - 5);

                destType = destType.ToLowerInvariant();
                if (destType != "mod" && destType != "xm")
                    throw new ApplicationException("-type must be xm or mod");

                StreamWriter logWriter = null;
                if (!string.IsNullOrEmpty(outputLog))
                {
                    string dir = Path.GetDirectoryName(outputLog);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    logWriter = new StreamWriter(outputLog, false, System.Text.Encoding.UTF8) { AutoFlush = true };
                    Console.SetOut(logWriter);
                    isRedirected = true;
                }

                BassWrapper.InitResources(IntPtr.Zero, bassEmail, bassCode);

                Console.WriteLine("[INFO] Reading XRNS data from: {0}", inputFile);

                SongDataFactory songDataFactory = new SongDataFactory();
                songDataFactory.ReportProgress += ReportProgress;

                RenoiseSong renoiseSong = songDataFactory.ExtractRenoiseSong(inputFile);
                SongData songData = songDataFactory.ExtractSongData(renoiseSong, inputFile);

                // 导出初始解析的 JSON 快照
                string baseDir = !string.IsNullOrEmpty(outputLog) ? Path.GetDirectoryName(Path.GetFullPath(outputLog)) : Path.GetDirectoryName(Path.GetFullPath(outputFile));
                string filePrefix = Path.GetFileNameWithoutExtension(inputFile);
                string inputJsonPath = Path.Combine(baseDir, filePrefix + ".input_songdata.json");
                string convertedJsonPath = Path.Combine(baseDir, filePrefix + ".converted_songdata.json");

                Console.WriteLine("[INFO] Exporting raw extracted SongData to JSON: {0}", inputJsonPath);
                File.WriteAllText(inputJsonPath, JsonConvert.SerializeObject(songData, Formatting.Indented));

                Console.WriteLine("[INFO] Starting format conversion: {0}", destType.ToUpperInvariant());
                DateTime dtStart = DateTime.Now;

                IConverter converter;
                if (destType.Equals("xm"))
                {
                    XmSettings settings = new XmSettings();
                    settings.VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode);
                    settings.Tempo = tempo == 0 ? songData.InitialBPM : tempo;
                    settings.TicksRow = ticks == 0 ? songData.TicksPerLine : ticks;

                    converter = new XMConverter(inputFile) { Settings = settings };
                }
                else
                {
                    ModSettings settings = new ModSettings();
                    settings.ForceProTrackerCompatibility = GetProtrackerCompatibilityMode(ptmode);
                    settings.NtscMode = ptNtsc;
                    settings.VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode);
                    settings.PortamentoLossThreshold = portamentoLossThreshold;

                    converter = new ModConverter(inputFile) { Settings = settings };
                }

                converter.EventProgress += ReportProgress;
                byte[] output = converter.Convert(songData);

                // 导出转换器内部状态（目标格式等价结构快照）
                if (converter.ConvertedSongData.Patterns != null)
                {
                    Console.WriteLine("[INFO] Exporting converted SongData snapshot to JSON: {0}", convertedJsonPath);
                    File.WriteAllText(convertedJsonPath, JsonConvert.SerializeObject(converter.ConvertedSongData, Formatting.Indented));
                }

                if (!outputFile.EndsWith("." + destType, StringComparison.InvariantCultureIgnoreCase))
                {
                    outputFile += "." + destType;
                }

                Utility.SaveByteArrayToFile(outputFile, output);

                TimeSpan ts = DateTime.Now.Subtract(dtStart);
                Console.WriteLine("[INFO] Conversion completed successfully.");
                Console.WriteLine("[INFO] Time elapsed: {0:F2} seconds", ts.TotalSeconds);
                Console.WriteLine("[INFO] Output size: {0} bytes", new FileInfo(outputFile).Length);

                if (logWriter != null)
                {
                    logWriter.Flush();
                    logWriter.Close();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FATAL EXCEPTION]");
                Console.WriteLine(ex.ToString());
                retcode = -1;
            }

            return retcode;
        }

        static VOLUME_SCALING_MODE GetVolumeScalingMode(string input)
        {
            if (string.IsNullOrEmpty(input)) return VOLUME_SCALING_MODE.SAMPLE;
            switch (char.ToUpper(input[0]))
            {
                case 'N': return VOLUME_SCALING_MODE.NONE;
                case 'S': return VOLUME_SCALING_MODE.SAMPLE;
                case 'C': return VOLUME_SCALING_MODE.COLUMN;
                default: throw new ApplicationException("Invalid volume scaling mode: " + input);
            }
        }

        static PROTRACKER_COMPATIBILITY_MODE GetProtrackerCompatibilityMode(string input)
        {
            if (string.IsNullOrEmpty(input)) return PROTRACKER_COMPATIBILITY_MODE.A3MAX;
            switch (char.ToUpper(input[0]))
            {
                case 'N': return PROTRACKER_COMPATIBILITY_MODE.NONE;
                case 'S': return PROTRACKER_COMPATIBILITY_MODE.B3MAX;
                case 'H': return PROTRACKER_COMPATIBILITY_MODE.A3MAX;
                default: throw new ApplicationException("Invalid ProTracker Compatibility mode: " + input);
            }
        }

        static void ReportProgress(object sender, EventReportProgressArgs e)
        {
            if (isRedirected || e.type == MsgType.ERROR || e.type == MsgType.WARNING)
            {
                Console.WriteLine(e.ToString());
            }
            else
            {
                try
                {
                    Console.Write("\r" + e.message.PadRight(Console.WindowWidth - 1));
                }
                catch
                {
                    Console.WriteLine(e.ToString());
                }
            }
        }
    }
}
