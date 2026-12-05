using NDesk.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Xrns2XMod;

namespace Xrns2XModCmd
{
    class Program
    {
        static StreamWriter logWriter = null;

        static int Main(string[] args)
        {
            int retcode = 0;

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
                    { "t|type=", "目标格式类型 (xm|mod)", v => destType = v },
                    { "ptmode=", "ProTracker兼容模式 (N|S|H)", v => ptmode = v },
                    { "ntsc=", "ProTracker Region", v => ptNtsc = v == null || Boolean.Parse(v) },
                    { "volscal|volumescaling=", "音量缩放模式 (N|S|C)", v => volumeScalingMode = v },
                    { "tempo=", "初始Tempo (仅XM)", v => tempo = int.Parse(v) },
                    { "ticks=", "初始Ticks/Row (仅XM)", v => ticks = int.Parse(v) },
                    { "portresh=", "滑音阈值 (0-4, 默认: 2)", (int v) => portamentoLossThreshold = v },
                    { "out=", "输出文件路径", v => outputFile = v },
                    { "log=", "日志输出路径", v => outputLog = v },
                    { "bass_email=", "BASS注册邮箱", v => bassEmail = v },
                    { "bass_code=", "BASS注册代码", v => bassCode = v }
                };

                List<string> extra = p.Parse(args);

                if (args.Length < 1 || extra.Count == 0)
                {
                    p.WriteOptionDescriptions(Console.Out);
                    return 0;
                }

                string inputFile = extra[0];
                if (!File.Exists(inputFile) || !string.Equals(Path.GetExtension(inputFile), ".xrns", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ApplicationException("必须指定有效的 .xrns 输入文件。");
                }

                if (string.IsNullOrEmpty(outputFile))
                {
                    outputFile = Path.Combine(Path.GetDirectoryName(inputFile), Path.GetFileNameWithoutExtension(inputFile));
                }

                string baseOutputDir = Path.GetDirectoryName(Path.GetFullPath(outputFile));
                string baseFileName = Path.GetFileNameWithoutExtension(outputFile);

                // 日志流设置
                if (!string.IsNullOrEmpty(outputLog))
                {
                    string logDir = Path.GetDirectoryName(outputLog);
                    if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
                    {
                        Directory.CreateDirectory(logDir);
                    }
                    logWriter = new StreamWriter(outputLog, false, Encoding.UTF8) { AutoFlush = true };
                }

                LogMessage($"开始处理文件: {inputFile}");

                BassWrapper.InitResources(IntPtr.Zero, bassEmail, bassCode);

                SongDataFactory songDataFactory = new SongDataFactory();
                songDataFactory.ReportProgress += OnReportProgress;

                LogMessage("解析 Renoise XML 数据...");
                RenoiseSong renoiseSong = songDataFactory.ExtractRenoiseSong(inputFile);
                SongData songData = songDataFactory.ExtractSongData(renoiseSong, inputFile);

                // 导出解析完成的原始 SongData JSON
                string sourceJsonPath = Path.Combine(baseOutputDir, $"{baseFileName}.source.json");
                LogMessage($"正在导出源解析数据状态至: {sourceJsonPath}");
                ExportSongDataAsJson(songData, sourceJsonPath);

                IConverter converter;
                destType = destType.ToLowerInvariant();

                if (destType == "xm")
                {
                    XmSettings settings = new XmSettings
                    {
                        VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode),
                        Tempo = tempo == 0 ? songData.InitialBPM : tempo,
                        TicksRow = ticks == 0 ? songData.TicksPerLine : ticks
                    };
                    converter = new XMConverter(inputFile) { Settings = settings };
                }
                else if (destType == "mod")
                {
                    ModSettings settings = new ModSettings
                    {
                        ForceProTrackerCompatibility = GetProtrackerCompatibilityMode(ptmode),
                        NtscMode = ptNtsc,
                        VolumeScalingMode = GetVolumeScalingMode(volumeScalingMode),
                        PortamentoLossThreshold = portamentoLossThreshold
                    };
                    converter = new ModConverter(inputFile) { Settings = settings };
                }
                else
                {
                    throw new ApplicationException("目标类型必须为 xm 或 mod。");
                }

                converter.EventProgress += OnReportProgress;

                LogMessage($"执行转换向目标格式 [{destType.ToUpper()}]...");
                byte[] outputBytes = converter.Convert(songData);

                if (outputBytes != null)
                {
                    string targetExt = "." + destType;
                    if (!outputFile.EndsWith(targetExt, StringComparison.OrdinalIgnoreCase))
                    {
                        outputFile += targetExt;
                    }
                    Utility.SaveByteArrayToFile(outputFile, outputBytes);
                    LogMessage($"转换成功，文件写入至: {outputFile} ({outputBytes.Length} 字节)");

                    // 导出转换器修改映射后的 ConvertedSongData JSON
                    if (converter.ConvertedSongData.Patterns != null)
                    {
                        string convertedJsonPath = Path.Combine(baseOutputDir, $"{baseFileName}.converted.json");
                        LogMessage($"正在导出转换落地数据状态至: {convertedJsonPath}");
                        ExportSongDataAsJson(converter.ConvertedSongData, convertedJsonPath);
                    }
                }
                else
                {
                    LogMessage("转换失败，未生成输出文件。", true);
                    retcode = -1;
                }
            }
            catch (Exception ex)
            {
                LogMessage($"[FATAL] 程序未处理异常: {ex.Message}\n{ex.StackTrace}", true);
                retcode = -1;
            }
            finally
            {
                logWriter?.Dispose();
            }

            return retcode;
        }

        private static void OnReportProgress(object sender, EventReportProgressArgs e)
        {
            string formatted = e.GetFormattedLog();
            LogMessage(formatted, e.Type == MsgType.ERROR);
        }

        private static void LogMessage(string message, bool isError = false)
        {
            if (isError)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Error.WriteLine(message);
                Console.ResetColor();
            }
            else
            {
                Console.WriteLine(message);
            }

            logWriter?.WriteLine(message);
        }

        private static void ExportSongDataAsJson(SongData data, string outputPath)
        {
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer
                {
                    MaxJsonLength = int.MaxValue,
                    RecursionLimit = 100
                };
                string json = serializer.Serialize(data);
                string formattedJson = FormatJson(json);
                File.WriteAllText(outputPath, formattedJson, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                LogMessage($"导出 JSON 失败: {ex.Message}\n{ex.StackTrace}", true);
            }
        }

        private static string FormatJson(string json)
        {
            var indent = 0;
            var quoted = false;
            var sb = new StringBuilder();
            for (var i = 0; i < json.Length; i++)
            {
                var ch = json[i];
                switch (ch)
                {
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (!quoted)
                        {
                            sb.AppendLine();
                            sb.Append(new string(' ', ++indent * 2));
                        }
                        break;
                    case '}':
                    case ']':
                        if (!quoted)
                        {
                            sb.AppendLine();
                            sb.Append(new string(' ', --indent * 2));
                        }
                        sb.Append(ch);
                        break;
                    case '"':
                        sb.Append(ch);
                        bool escaped = false;
                        var index = i;
                        while (index > 0 && json[--index] == '\\')
                            escaped = !escaped;
                        if (!escaped)
                            quoted = !quoted;
                        break;
                    case ',':
                        sb.Append(ch);
                        if (!quoted)
                        {
                            sb.AppendLine();
                            sb.Append(new string(' ', indent * 2));
                        }
                        break;
                    case ':':
                        sb.Append(ch);
                        if (!quoted)
                            sb.Append(" ");
                        break;
                    default:
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        static VOLUME_SCALING_MODE GetVolumeScalingMode(string input)
        {
            switch (input.ToUpper().FirstOrDefault())
            {
                case 'N': return VOLUME_SCALING_MODE.NONE;
                case 'C': return VOLUME_SCALING_MODE.COLUMN;
                default: return VOLUME_SCALING_MODE.SAMPLE;
            }
        }

        static PROTRACKER_COMPATIBILITY_MODE GetProtrackerCompatibilityMode(string input)
        {
            switch (input.ToUpper().FirstOrDefault())
            {
                case 'N': return PROTRACKER_COMPATIBILITY_MODE.NONE;
                case 'S': return PROTRACKER_COMPATIBILITY_MODE.B3MAX;
                default: return PROTRACKER_COMPATIBILITY_MODE.A3MAX;
            }
        }
    }
}
