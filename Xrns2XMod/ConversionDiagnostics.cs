//
// ConversionDiagnostics.cs
// Full-stack error formatting, error counting and JSON state dumps for Xrns2XMod.
//
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Xrns2XMod
{
    /// <summary>
    /// Central formatting for conversion errors: always includes the exception type,
    /// message and (up to a limit) the full stack trace with inner exceptions.
    /// </summary>
    public static class ConversionDiagnostics
    {
        /// <summary>Total number of ERROR entries formatted since last Reset().</summary>
        public static int ErrorCount { get; private set; }

        /// <summary>Total number of WARNING entries formatted since last Reset().</summary>
        public static int WarningCount { get; private set; }

        /// <summary>
        /// After this many errors, stack traces are omitted to keep the log readable.
        /// The first N errors always carry the full trace.
        /// </summary>
        public static int MaxStackTraceErrors = 200;

        private static int stackTracesPrinted;

        public static void Reset()
        {
            ErrorCount = 0;
            WarningCount = 0;
            stackTracesPrinted = 0;
        }

        public static string FormatError(string context, Exception ex)
        {
            ErrorCount++;
            return Format("ERROR", context, ex);
        }

        public static string FormatWarning(string context, Exception ex)
        {
            WarningCount++;
            return Format("WARNING", context, ex);
        }

        private static string Format(string level, string context, Exception ex)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append('[').Append(level).Append("] ");

            if (!string.IsNullOrEmpty(context))
                sb.Append(context).Append(": ");

            if (ex == null)
            {
                sb.Append("(null exception)");
                return sb.ToString();
            }

            sb.Append(ex.GetType().FullName).Append(": ").Append(ex.Message);

            // ex.ToString() already contains the full stack trace plus inner exceptions
            if (stackTracesPrinted < MaxStackTraceErrors)
            {
                stackTracesPrinted++;
                sb.AppendLine();
                sb.Append(IndentBlock(ex.ToString()));
            }

            return sb.ToString();
        }

        private static string IndentBlock(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            return "  " + text
                .Replace("\r\n", "\r\n  ")
                .Replace("\n", "\n  ")
                .Replace("\r", "\r  ");
        }
    }

    /// <summary>
    /// Serializes internal state (SongData snapshots, converter internals) to JSON.
    /// byte[] fields are written as { "length": n, "hex": "..." } so that the output
    /// stays diff-friendly (the pattern order table would otherwise be base64).
    /// </summary>
    public static class StateDump
    {
        public static string ToJson(object data)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            serializer.RecursionLimit = 512;
            serializer.RegisterConverters(new JavaScriptConverter[] { new ByteArrayHexConverter() });
            return serializer.Serialize(data);
        }

        public static void ToJsonFile(object data, string path)
        {
            File.WriteAllText(path, ToJson(data), Encoding.UTF8);
        }
    }

    public class ByteArrayHexConverter : JavaScriptConverter
    {
        public override IEnumerable<Type> SupportedTypes
        {
            get { return new Type[] { typeof(byte[]) }; }
        }

        public override object Deserialize(IDictionary<string, object> dictionary, Type type, JavaScriptSerializer serializer)
        {
            return null; // deserialization of dumps is not needed
        }

        public override IDictionary<string, object> Serialize(object obj, JavaScriptSerializer serializer)
        {
            byte[] bytes = obj as byte[];
            if (bytes == null)
                return null;

            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));

            Dictionary<string, object> result = new Dictionary<string, object>();
            result["length"] = bytes.Length;
            result["hex"] = sb.ToString();
            return result;
        }
    }
}
