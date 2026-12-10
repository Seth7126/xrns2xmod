using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xrns2XMod
{
    public interface IConverter
    {
        event ProgressHandler EventProgress;

        byte[] Convert(SongData song);

        /// <summary>
        /// Returns a JSON snapshot of the converter internal state
        /// (sample info arrays, per-channel playback state, etc.).
        /// Must not throw: implementations must catch their own errors.
        /// </summary>
        string DumpInternalStateJson();
    }
}
