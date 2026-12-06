using NDesk.Options;
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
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

        static TextWriter logWriter = null;

        static int Main(string[] args)
        {
            int retcode = 0;
            string outputFile = string.Empty;
            string outputLog = null;
            string destType = "xm";
            string ptmode = "H";
            bool ptNtsc = false;
            string volumeScalingMode = "S";
            int portamentoLossThreshold = 2;
            int tempo = 0;
            int ticks = 0;
            string bassEmail = null;
            string bassCode = null;

            var p = new OptionSet() {
                { "t|type=", "目标文件格式 (xm|mod)", v => destType = v },
                { "ptmode=", "ProTracker兼容模式 (N|S|H)", v => ptmode = v },
                { "ntsc=", "ProTracker制式区域", v => ptNtsc = v == null || Boolean.Parse(v) },
                { "volscal|volumescaling=", "音量缩放模式 (N|S|C)", v => volumeScalingMode = v },
                { "tempo=", "初始速度 BPM", v => tempo = int.Parse(v) },
                { "ticks=", "初始每行Tick数", v => ticks = int.Parse(v) },
                { "portresh=", "滑音阈值 (0-4)", (int v) => portamentoLossThreshold = v },
                { "out=", "输出文件路径", v => outputFile = v },
                { "log=", "日志输出路径", v => outputLog = v },
                { "bass_email=", "BASS注册邮箱", v => bassEmail = v },
                { "bass_code=", "BASS注册码", v => bassCode = v }
            };

            List<string> extra;
            try
            {
                extra = p.Parse(args);
            }
            catch (Exception ex)
            {
                Console.WriteLine("命令行参数解析错误: " + ex.Message);
                return -1;
            }

            if (extra.Count != 1)
            {
                Console.WriteLine("错误: 必须指定一个合法的 XRNS 输入文件。");
                return -1;
            }

            string inputFile = extra[0];
            if (string.IsNullOrEmpty(outputFile))
            {
                outputFile = Path.ChangeExtension(inputFile, destType.ToLowerInvariant());
            }

            // 日志文件初始化
            if (!string.IsNullOrEmpty(outputLog))
            {
                try
                {
                    string logDir = Path.GetDirectoryName(outputLog);
                    if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
                        Directory.CreateDirectory(logDir);

                    logWriter = new StreamWriter(outputLog, false, System.Text.Encoding.UTF8) { AutoFlush = true };
                }
                catch (Exception ex)
                {
                    Console.WriteLine("创建日志文件失败: " + ex.ToString());
                }
            }

            try
            {
                Log("=== 开始转换任务 ===");
                Log(string.Format("输入文件: {0}", inputFile));
                Log(string.Format("输出文件: {0}", outputFile));

                BassWrapper.InitResources(IntPtr.Zero, bassEmail, bassCode);

                SongDataFactory songDataFactory = new SongDataFactory();
                songDataFactory.ReportProgress += OnReportProgress;

                Log("解析 XRNS 数据包...");
                RenoiseSong renoiseSong = songDataFactory.ExtractRenoiseSong(inputFile);
                SongData songData = songDataFactory.ExtractSongData(renoiseSong, inputFile);

                // 导出提取自 Song.xml 的原始数据结构 JSON
                string baseExportDir = Path.GetDirectoryName(Path.GetFullPath(outputFile));
                string baseFileName = Path.GetFileNameWithoutExtension(outputFile);
                string sourceJsonPath = Path.Combine(baseExportDir, baseFileName + "_source.json");
                string convertedJsonPath = Path.Combine(baseExportDir, baseFileName + "_converted.json");

                Log(string.Format("正在持久化源数据结构至: {0}", sourceJsonPath));
                File.WriteAllText(sourceJsonPath, JsonConvert.SerializeObject(songData, Formatting.Indented));

                IConverter converter = null;
                destType = destType.ToLowerInvariant();

                if (destType == "xm")
                {
                    XmSettings settings = new XmSettings();
                    settings.Tempo = tempo == 0 ? songData.InitialBPM : tempo;
                    settings.TicksRow = ticks == 0 ? songData.TicksPerLine : ticks;
                    settings.VolumeScalingMode = volumeScalingMode.ToUpper() == "N" ? VOLUME_SCALING_MODE.NONE :
                                                (volumeScalingMode.ToUpper() == "C" ? VOLUME_SCALING_MODE.COLUMN : VOLUME_SCALING_MODE.SAMPLE);

                    converter = new XMConverter(inputFile);
                    ((XMConverter)converter).Settings = settings;
                }
                else
                {
                    ModSettings settings = new ModSettings();
                    settings.ForceProTrackerCompatibility = ptmode.ToUpper() == "N" ? PROTRACKER_COMPATIBILITY_MODE.NONE :
                                                            (ptmode.ToUpper() == "S" ? PROTRACKER_COMPATIBILITY_MODE.B3MAX : PROTRACKER_COMPATIBILITY_MODE.A3MAX);
                    settings.NtscMode = ptNtsc;
                    settings.PortamentoLossThreshold = portamentoLossThreshold;
                    settings.VolumeScalingMode = volumeScalingMode.ToUpper() == "N" ? VOLUME_SCALING_MODE.NONE : VOLUME_SCALING_MODE.SAMPLE;

                    converter = new ModConverter(inputFile);
                    ((ModConverter)converter).Settings = settings;
                }

                converter.EventProgress += OnReportProgress;

                Log(string.Format("开始执行 {0} 编码与格式映射...", destType.ToUpper()));
                byte[] outputData = converter.Convert(songData);

                // 导出转换器内部状态/转换后数据结构 JSON
                if (converter.ConvertedSongData.Patterns != null)
                {
                    Log(string.Format("正在持久化转换后数据结构至: {0}", convertedJsonPath));
                    File.WriteAllText(convertedJsonPath, JsonConvert.SerializeObject(converter.ConvertedSongData, Formatting.Indented));
                }

                Utility.SaveByteArrayToFile(outputFile, outputData);
                Log(string.Format("转换成功完成。生成文件大小: {0} 字节", outputData.Length));
            }
            catch (Exception ex)
            {
                Log("[FATAL] 转换过程中发生未捕获致命异常:");
                Log(ex.ToString());
                retcode = -1;
            }
            finally
            {
                if (logWriter != null)
                {
                    logWriter.Flush();
                    logWriter.Close();
                }
            }

            return retcode;
        }

        private static void OnReportProgress(object sender, EventReportProgressArgs e)
        {
            Log(e.ToString());
        }

        private static void Log(string message)
        {
            string output = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}", DateTime.Now, message);
            Console.WriteLine(output);
            if (logWriter != null)
            {
                logWriter.WriteLine(output);
            }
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


        static void ReportProgress(object sender, EventReportProgressArgs e)
        {
            Console.CursorLeft = 0;

            Console.CursorLeft = cursorLeftPosition;

            Console.WriteLine(" ");

            Console.CursorLeft = 0;

            Console.Write(e.message);

        }

    }

}
