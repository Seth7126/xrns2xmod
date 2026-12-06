using System;

namespace Xrns2XMod
{
    public delegate void ProgressHandler(object sender, EventReportProgressArgs e);

    public enum MsgType 
    { 
        INFO,
        WARNING,
        ERROR 
    };

    public class EventReportProgressArgs : EventArgs
    {
        public string message;
        public MsgType type;
        public Exception Exception { get; set; }
        public int? PatternIndex { get; set; }
        public int? RowIndex { get; set; }
        public int? ChannelIndex { get; set; }

        public EventReportProgressArgs(string message)
        {
            this.message = message;
            this.type = MsgType.INFO;
        }

        public EventReportProgressArgs(string message, MsgType type)
        {
            this.message = message;
            this.type = type;
        }

        public EventReportProgressArgs(string message, Exception ex, int? pattern = null, int? row = null, int? channel = null)
        {
            this.message = message;
            this.type = MsgType.ERROR;
            this.Exception = ex;
            this.PatternIndex = pattern;
            this.RowIndex = row;
            this.ChannelIndex = channel;
        }

        public override string ToString()
        {
            string context = string.Empty;
            if (PatternIndex.HasValue || RowIndex.HasValue || ChannelIndex.HasValue)
            {
                context = string.Format("[Context: Pat={0}, Row={1}, Ch={2}] ", 
                    PatternIndex.HasValue ? PatternIndex.Value.ToString() : "*",
                    RowIndex.HasValue ? RowIndex.Value.ToString() : "*",
                    ChannelIndex.HasValue ? ChannelIndex.Value.ToString() : "*");
            }

            if (type == MsgType.ERROR)
            {
                string exDetails = Exception != null ? string.Format("{0}Exception Details:{0}{1}", Environment.NewLine, Exception.ToString()) : string.Empty;
                return string.Format("[ERROR] {0}{1}{2}", context, message, exDetails);
            }
            if (type == MsgType.WARNING)
            {
                return string.Format("[WARNING] {0}{1}", context, message);
            }

            return message;
        }
    }
}
