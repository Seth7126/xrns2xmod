using System;

namespace Xrns2XMod
{
    public interface IConverter
    {
        event ProgressHandler EventProgress;

        byte[] Convert(SongData song);

        /// <summary>
        /// 暴露转换后最终写入格式的内部状态数据，用于与初始解析数据进行差分比对
        /// </summary>
        SongData ConvertedSongData { get; }
    }
}
