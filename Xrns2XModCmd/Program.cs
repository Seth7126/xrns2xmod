using NDesk.Options;
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Xrns2XMod;

namespace Xrns2XModCmd
{
    class Program
    {
        const int freeSpaceForMessaging = 50;

        const int cursorLeftPosition = freeSpaceForMessaging + 2;

        static readonly string[] VOLUME_SCALING_AVAILABLE_MODE = new string[] { "N", "S", "C" };
        static readonly string[] FORCE_PROTRACKER_COMPATIBILITY_AVAILABLE_MODE = new string[] { "N", "S", "H" };

        private static StreamWriter logWriter = null;

        private static void PrintUsage(OptionSet p)
        {
            Console.WriteLine("usage:");
            Console.WriteLine("Xrns2XmodCmd.exe <input-file> [options]");
            Console.WriteLine("options:");

            p.WriteOptionDescriptions(Console.Out);
        }

        // not used
        const int DEFAULT_TEMPO = 125;
        const int DEFAULT_TICKS = 6;

        static int Main(string[] args)
        {
            int retcode = 0;

            try
            {
                string destType = "xm";
                string ptmode = "H";
                bool ptNtsc = false;
                string volumeScalingMode = "S";
                bool downgrade = false;
                bool replaceZK = false;
                bool strict = false;
                string outputFile = string.Empty;
                string outputLog = null;
                string bassEmail = null;
                string bassCode = null;
                int portamentoLossThreshold = 2;
                int tempo = 0;
                int ticks = 0;

                ConversionDiagnostics.Reset();

                var p = new OptionSet() {
                    { "t|type=", "the destination format type (xm|mod).",
                      v => destType = v },
                    { "ptmode=", "ProTracker compatibility (affects only mod) (N(one)|S(oftware)|H(ardware)) (default: Hardware)",
                      v => ptmode = v },
                    { "ntsc=", "ProTracker Region (affects only mod) (default: false)",
                      v => ptNtsc = v == null || Boolean.Parse(v) == true },
                    { "volscal|volumescaling=", "volume scaling mode (N(one)|S(ample)|C(olumn))",
                      v => volumeScalingMode = v },
                    { "tempo=" , "the initial tempo value (affects only xm)", v => tempo = int.Parse(v) },
                    { "ticks=" , "the initial ticks/row value (affects only xm)", v => ticks = int.Parse(v) },
                    { "portresh=", "Portamento treshold value (0-4, default: 2) (affects only mod)",
                      (int v) => portamentoLossThreshold = v  },
                    { "out=", "the <output-file>",
                      v => outputFile = v },
                    { "log=", "the <output-log>",
                      v => outputLog = v },
                    { "bass_email=", "bass registered email",
                      v => bassEmail = v },
                    { "bass_code=", "bass registered code",
                      v => bassCode = v },
                    { "strict", "return exit code -1 when at least one ERROR was logged (default: best effort output)",
                      v => strict = v != null },
                };

                List<string> extra;
                try
                {
                    extra = p.Parse(args);
                }
                catch (OptionException e)
                {
                    Console.WriteLine(e.Message);
                    return -1;
                }

                if (args.Length < 1)
                {
                    PrintUsage(p);
                }
                else
                {
                    string inputFile;

                    if (extra.Count == 1)
                    {
                        inputFile = extra[0];

                        if (!File.Exists(inputFile) || !Path.GetExtension(inputFile).Equals(".xrns", StringComparison.InvariantCultureIgnoreCase))
                        {
                            throw new ApplicationException("A valid xrns input file must be specified");
                        }
                    }
                    else
                        throw new ApplicationException("wrong argument number");

                    // output file
                    if (string.IsNullOrEmpty(outputFile))
                        outputFile = inputFile.Remove(inputFile.Length - 5); // default output file, same as input without .xrns extension

                    // destination format
                    destType = destType.ToLowerInvariant();

                    if ((destType.Equals("mod") || destType.Equals("xm")) == false)
                        throw new ApplicationException("-type must be xm or mod");

                    // log file (fixed: the directory check now tests the directory of the log,
                    // not the log file path itself)
                    if (string.IsNullOrEmpty(outputLog) == false)
                    {
                        string logFullPath = Path.GetFullPath(outputLog);
                        string logDir = Path.GetDirectoryName(logFullPath);

                        if (!string.IsNullOrEmpty(logDir) && Directory.Exists(logDir) == false)
                            throw new ApplicationException("invalid log path");

                        logWriter = new StreamWriter(outputLog);
                        logWriter.AutoFlush = true;
                        Console.SetOut(logWriter);
                    }

                    if (downgrade)
                    {
                        XrnsManager manager = new XrnsManager(inputFile);

                        Console.WriteLine("Loading file...");

                        Console.Write("Starting downgrade ");

                        if (replaceZK)
                            Console.Write("and replacing ZK commands ");

                        Console.WriteLine("...");

                        try
                        {
                            manager.DowngradeSong(replaceZK);

                            Console.WriteLine("Downgrade completed");
                        }
                        catch (XrnsException e)
                        {
                            Console.WriteLine(e.Message);
                            retcode = -1;
                        }

                        return retcode;
                    }

                    BassWrapper.InitResources(IntPtr.Zero, bassEmail, bassCode);

                    Console.WriteLine("Reading xrns data...");

                    SongDataFactory songDataFactory = new SongDataFactory();

                    songDataFactory.ReportProgress += ReportProgress;

                    RenoiseSong renoiseSong = songDataFactory.ExtractRenoiseSong(inputFile);

                    SongData songData = songDataFactory.ExtractSongData(renoiseSong, inputFile);

                    // snapshot #1: the parsed SongData, serialized BEFORE the converter touches it
                    string songDataBeforeJson = null;
                    try
                    {
                        songDataBeforeJson = StateDump.ToJson(songData);
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine(ConversionDiagnostics.FormatWarning("serializing SongData (before)", e));
                    }

                    byte[] output;

                    IConverter converter = null;

                    Console.Write(Environment.NewLine);

                    Console.WriteLine("File is ok, now it's time to convert.");
                    Console.WriteLine("{0} conversion has started... please wait ", destType);

                    DateTime dtStart = DateTime.Now;

                    if (destType.Equals("xm"))
                    {
                        XmSettings settings = new XmSettings();

                        if (tempo == 0)
                            tempo = songData.InitialBPM;
                        if (ticks == 0)
                            ticks = songData.TicksPerLine;

                        settings.VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode);
                        settings.Tempo = tempo;
                        settings.TicksRow = ticks;

                        converter = new XMConverter(inputFile);
                        converter.EventProgress += ReportProgress;

                        ((XMConverter)converter).Settings = settings;
                    }
                    else
                    {
                        ModSettings settings = new ModSettings();

                        settings.ForceProTrackerCompatibility = GetProtrackerCompatibilityMode(ptmode);
                        settings.NtscMode = ptNtsc;
                        settings.VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode);
                        settings.PortamentoLossThreshold = portamentoLossThreshold;

                        settings.printSettings();

                        if (portamentoLossThreshold < 0 || portamentoLossThreshold > 4)
                            throw new ApplicationException("invalid portamento loss threshold value (valid range: 0-4)");
                        if (settings.VolumeScalingMode == VOLUME_SCALING_MODE.COLUMN)
                            throw new ApplicationException("invalid volume scaling mode for MOD");

                        converter = new ModConverter(inputFile);
                        converter.EventProgress += ReportProgress;

                        ((ModConverter)converter).Settings = settings;
                    }

                    // the state dumps live next to the log (or next to the output file if no log)
                    string dumpBase = GetDumpBasePath(outputLog, outputFile);

                    try
                    {
                        output = converter.Convert(songData);

                        if (output == null)
                            throw new ApplicationException("conversion returned no data");
                    }
                    finally
                    {
                        // dumps are written even when Convert throws, to preserve the failure state
                        WriteDumpFile(dumpBase + ".songdata.before.json", songDataBeforeJson);

                        WriteDumpFile(dumpBase + ".songdata.after.json", SafeToJson(() => StateDump.ToJson(songData)));

                        if (converter != null)
                            WriteDumpFile(dumpBase + ".converter-state.json", SafeToJson(converter.DumpInternalStateJson));
                    }

                    outputFile = System.Text.RegularExpressions.Regex.Match(outputFile, @"(?:(?!\.(mod|xm)$).)*").Value;

                    string outputFileExt = System.Text.RegularExpressions.Regex.Match(outputFile, @"\.(mod | xm)$").Value;

                    // add extension to output file in case user has not already specified it
                    if (!outputFileExt.Equals("." + destType, StringComparison.CurrentCultureIgnoreCase))
                    {
                        outputFile += '.' + destType;
                    }

                    Utility.SaveByteArrayToFile(outputFile, output);

                    TimeSpan ts = DateTime.Now.Subtract(dtStart);

                    Console.WriteLine("\nDone");
                    Console.WriteLine("Time elapsed: {0}", ts.TotalSeconds);
                    Console.WriteLine("Output file size: {0} bytes", new FileInfo(outputFile).Length);

                    Console.WriteLine("Errors: {0}, Warnings: {1}", ConversionDiagnostics.ErrorCount, ConversionDiagnostics.WarningCount);

                    if (strict && ConversionDiagnostics.ErrorCount > 0)
                        retcode = -1;
                }
            }
            catch (Exception e)
            {
                // full stack trace instead of e.Message only
                Console.WriteLine(ConversionDiagnostics.FormatError("unhandled (conversion aborted)", e));
                retcode = -1;
            }
            finally
            {
                try
                {
                    if (logWriter != null)
                    {
                        logWriter.Flush();
                        logWriter.Close();
                    }
                }
                catch
                {
                    // ignore errors while closing the log
                }
            }

            return retcode;
        }

        static VOLUME_SCALING_MODE GetVolumeScalingMode(string input)
        {
            VOLUME_SCALING_MODE mode = VOLUME_SCALING_MODE.SAMPLE;

            input = input.ToUpper();

            if (VOLUME_SCALING_AVAILABLE_MODE.Contains(input))
            {

                switch (input.ToCharArray()[0])
                {
                    case 'N':
                        mode = VOLUME_SCALING_MODE.NONE;
                        break;
                    case 'S':
                        mode = VOLUME_SCALING_MODE.SAMPLE;
                        break;
                    case 'C':
                        mode = VOLUME_SCALING_MODE.COLUMN;
                        break;
                }
            }
            else
                throw new ApplicationException("Invalid volume scaling specified");

            return mode;
        }

        static PROTRACKER_COMPATIBILITY_MODE GetProtrackerCompatibilityMode(string input)
        {
            PROTRACKER_COMPATIBILITY_MODE mode = PROTRACKER_COMPATIBILITY_MODE.A3MAX;

            input = input.ToUpper();

            if (FORCE_PROTRACKER_COMPATIBILITY_AVAILABLE_MODE.Contains(input))
            {

                switch (input.ToCharArray()[0])
                {
                    case 'N':
                        mode = PROTRACKER_COMPATIBILITY_MODE.NONE;
                        break;
                    case 'S':
                        mode = PROTRACKER_COMPATIBILITY_MODE.B3MAX;
                        break;
                    case 'H':
                        mode = PROTRACKER_COMPATIBILITY_MODE.A3MAX;
                        break;
                }
            }
            else
                throw new ApplicationException("Invalid ProTracker Compatibiltiy mode specified");

            return mode;
        }

        /// <summary>
        /// Base path (without extension) for the state dump JSON files:
        /// derived from the log file when given, otherwise from the output file.
        /// </summary>
        static string GetDumpBasePath(string outputLog, string outputFile)
        {
            try
            {
                string referenceFile = string.IsNullOrEmpty(outputLog) ? outputFile : outputLog;

                string full = Path.GetFullPath(referenceFile);
                string dir = Path.GetDirectoryName(full);
                string name = Path.GetFileNameWithoutExtension(full);

                if (string.IsNullOrEmpty(dir))
                    dir = ".";

                return Path.Combine(dir, name);
            }
            catch
            {
                return "xrns2xmod-state";
            }
        }

        static string SafeToJson(Func<string> serializer)
        {
            try
            {
                return serializer();
            }
            catch (Exception e)
            {
                return ConversionDiagnostics.FormatWarning("serializing state dump", e);
            }
        }

        static void WriteDumpFile(string path, string json)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || json == null)
                    return;

                File.WriteAllText(path, json, Encoding.UTF8);

                Console.WriteLine("State dump written: {0}", path);
            }
            catch (Exception e)
            {
                Console.WriteLine(ConversionDiagnostics.FormatWarning("writing state dump " + path, e));
            }
        }

        static void ReportProgress(object sender, EventReportProgressArgs e)
        {
            // plain full lines: multi-line error dumps (stack traces) must stay readable
            // in both the console and the log file
            Console.WriteLine(e.message);
        }

    }

}
