using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Record.Excel
{
    /// <summary>
    /// 圧縮済みの ZIP エントリの中身（CRC と元の長さを含む）。
    /// 一度圧縮すれば何度でも書き出せるため、内容の変わらないシートは書き出しのたびに圧縮し直さずに済む。
    /// </summary>
    internal sealed class ZipPart
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private ZipPart(byte[] data, uint crc, int length, bool deflated)
        {
            Data = data;
            Crc = crc;
            Length = length;
            Deflated = deflated;
        }

        /// <summary>格納するデータ（Deflated なら圧縮後）。</summary>
        public byte[] Data { get; }

        /// <summary>元のデータの CRC-32。</summary>
        public uint Crc { get; }

        /// <summary>元のデータの長さ。</summary>
        public int Length { get; }

        /// <summary>Deflate で圧縮しているか（空のデータは無圧縮で格納する）。</summary>
        public bool Deflated { get; }

        public static ZipPart FromText(string text)
        {
            return FromBytes(Utf8.GetBytes(text ?? ""));
        }

        public static ZipPart FromBytes(byte[] bytes)
        {
            var crc = Crc32.Compute(bytes);
            if (bytes.Length == 0) return new ZipPart(bytes, crc, 0, false);
            using (var ms = new MemoryStream(bytes.Length / 4 + 64))
            {
                using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    deflate.Write(bytes, 0, bytes.Length);
                }
                return new ZipPart(ms.ToArray(), crc, bytes.Length, true);
            }
        }

        /// <summary>元の文字列（UTF-8）に戻す。</summary>
        public string ReadText()
        {
            if (!Deflated) return Utf8.GetString(Data);
            using (var input = new DeflateStream(new MemoryStream(Data), CompressionMode.Decompress))
            using (var reader = new StreamReader(input, Utf8))
            {
                return reader.ReadToEnd();
            }
        }
    }

    /// <summary>圧縮済みのエントリを並べて ZIP ファイルを書き出す。</summary>
    internal static class ZipPackage
    {
        private const ushort Version = 20;
        private const ushort MethodStored = 0;
        private const ushort MethodDeflate = 8;
        private const ushort FlagUtf8Name = 0x0800;

        public static void Write(Stream output, IList<KeyValuePair<string, ZipPart>> entries, DateTime time)
        {
            if (entries.Count > ushort.MaxValue) throw new ArgumentException("エントリが多すぎます。", nameof(entries));

            var year = Math.Min(Math.Max(time.Year, 1980), 2107);
            var dosTime = (ushort)((time.Hour << 11) | (time.Minute << 5) | (time.Second / 2));
            var dosDate = (ushort)(((year - 1980) << 9) | (time.Month << 5) | time.Day);

            var names = new byte[entries.Count][];
            var flags = new ushort[entries.Count];
            var offsets = new uint[entries.Count];
            long position = 0;

            using (var w = new BinaryWriter(output, Encoding.UTF8, true))
            {
                for (var i = 0; i < entries.Count; i++)
                {
                    var name = entries[i].Key;
                    var part = entries[i].Value;
                    names[i] = Encoding.UTF8.GetBytes(name);
                    flags[i] = IsAscii(name) ? (ushort)0 : FlagUtf8Name;
                    offsets[i] = checked((uint)position);

                    w.Write(0x04034b50u);
                    w.Write(Version);
                    w.Write(flags[i]);
                    w.Write(part.Deflated ? MethodDeflate : MethodStored);
                    w.Write(dosTime);
                    w.Write(dosDate);
                    w.Write(part.Crc);
                    w.Write((uint)part.Data.Length);
                    w.Write((uint)part.Length);
                    w.Write((ushort)names[i].Length);
                    w.Write((ushort)0);
                    w.Write(names[i]);
                    w.Write(part.Data);
                    position += 30 + names[i].Length + part.Data.Length;
                }

                var directoryOffset = checked((uint)position);
                long directorySize = 0;
                for (var i = 0; i < entries.Count; i++)
                {
                    var part = entries[i].Value;
                    w.Write(0x02014b50u);
                    w.Write(Version);
                    w.Write(Version);
                    w.Write(flags[i]);
                    w.Write(part.Deflated ? MethodDeflate : MethodStored);
                    w.Write(dosTime);
                    w.Write(dosDate);
                    w.Write(part.Crc);
                    w.Write((uint)part.Data.Length);
                    w.Write((uint)part.Length);
                    w.Write((ushort)names[i].Length);
                    w.Write((ushort)0); // 拡張フィールド
                    w.Write((ushort)0); // コメント
                    w.Write((ushort)0); // ディスク番号
                    w.Write((ushort)0); // 内部属性
                    w.Write(0u); // 外部属性
                    w.Write(offsets[i]);
                    w.Write(names[i]);
                    directorySize += 46 + names[i].Length;
                }

                w.Write(0x06054b50u);
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write((ushort)entries.Count);
                w.Write((ushort)entries.Count);
                w.Write(checked((uint)directorySize));
                w.Write(directoryOffset);
                w.Write((ushort)0);
            }
        }

        private static bool IsAscii(string s)
        {
            foreach (var c in s)
            {
                if (c > 0x7F) return false;
            }
            return true;
        }
    }

    /// <summary>CRC-32（ZIP で使う多項式 0xEDB88320）。</summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = CreateTable();

        public static uint Compute(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            for (var i = 0; i < data.Length; i++)
            {
                crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] CreateTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }
    }
}
