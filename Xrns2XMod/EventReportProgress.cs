using System;
using System.Text;

namespace Xrns2XMod
{
    public delegate void ProgressHandler(object sender, EventReportProgressArgs e);

    public enum MsgType 
    { 
        INFO,
        WARNING,
        ERROR 
    }

    public class EventReportProgressArgs : EventArgs
    {
        public string Message { get; set; }
        public MsgType Type { get; set; }
        public Exception Exception { get; set; }
        public int? PatternIndex { get; set; }
        public int? RowIndex { get; set; }
        public int? ChannelIndex { get; set; }
        public int? InstrumentIndex { get; set; }

        public EventReportProgressArgs(string message, MsgType type = MsgType.INFO, Exception ex = null)
        {
            this.Message = message;
            this.Type = type;
            this.Exception = ex;
        }

        public EventReportProgressArgs(string message, int pattern, int row, int channel, Exception ex = null)
        {
            this.Message = message;
            this.Type = MsgType.ERROR;
            this.PatternIndex = pattern;
            this.RowIndex = row;
            this.ChannelIndex = channel;
            this.Exception = ex;
        }

        public string GetFormattedLog()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{Type}] ");

            if (PatternIndex.HasValue || RowIndex.HasValue || ChannelIndex.HasValue || InstrumentIndex.HasValue)
            {
                sb.Append("[Context: ");
                if (PatternIndex.HasValue) sb.Append($"Pattern:{PatternIndex.Value} ");
                if (RowIndex.HasValue) sb.Append($"Row:{RowIndex.Value} ");
                if (ChannelIndex.HasValue) sb.Append($"Channel:{ChannelIndex.Value} ");
                if (InstrumentIndex.HasValue) sb.Append($"Inst:{InstrumentIndex.Value} ");
                sb.Append("] ");
            }

            sb.Append(Message);

            if (Exception != null)
            {
                sb.AppendLine();
                sb.AppendLine("Exception Details:");
                sb.AppendLine($"Message: {Exception.Message}");
                sb.AppendLine($"Type: {Exception.GetType().FullName}");
                sb.AppendLine($"StackTrace:\n{Exception.StackTrace}");
                if (Exception.InnerException != null)
                {
                    sb.AppendLine($"InnerException: {Exception.InnerException.Message}");
                    sb.AppendLine($"Inner StackTrace:\n{Exception.InnerException.StackTrace}");
                }
            }
            return sb.ToString();
        }
    }
}
