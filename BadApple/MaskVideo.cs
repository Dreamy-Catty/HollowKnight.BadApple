using System;
using System.IO;
using UnityEngine;

namespace BadApple
{
    /// <summary>
    /// Lee badapple.bam (generado por tools/convert_video.py).
    /// Cada fotograma es RLE de pares [valor][largo varint]; valor 0 = silueta (transparente),
    /// 1..255 = gris del fondo del MV.
    /// </summary>
    public class MaskVideo
    {
        public int Width, Height, FrameCount;
        public float Fps;

        private byte[] data;
        private int[] offsets;
        private bool hasAlpha;

        public static MaskVideo Load(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes[0] != 'B' || bytes[1] != 'A' || bytes[2] != 'M' || (bytes[3] != '1' && bytes[3] != '2'))
                throw new InvalidDataException("badapple.bam is not a valid mask file");

            var v = new MaskVideo
            {
                data = bytes,
                hasAlpha = bytes[3] == '2',
                Width = BitConverter.ToInt32(bytes, 4),
                Height = BitConverter.ToInt32(bytes, 8),
                FrameCount = BitConverter.ToInt32(bytes, 12),
                Fps = BitConverter.ToSingle(bytes, 16)
            };

            v.offsets = new int[v.FrameCount];
            int pos = 20;
            for (int i = 0; i < v.FrameCount; i++)
            {
                int len = BitConverter.ToInt32(bytes, pos);
                v.offsets[i] = pos + 4;
                pos += 4 + len;
            }
            return v;
        }

        public float Duration => FrameCount / Fps;

        private readonly byte[][][] runs = BuildRuns();

        private static byte[][][] BuildRuns()
        {
            var tables = new byte[3][][];
            for (int mode = 0; mode < 3; mode++)
            {
                tables[mode] = new byte[256][];
                for (int value = 0; value < 256; value++)
                {
                    var block = new byte[1024 * 4];
                    byte color = (byte)(mode == 1 ? 0 : mode == 2 ? 255 : value);
                    for (int i = 0; i < block.Length; i += 4)
                    {
                        if (value != 0)
                        {
                            block[i] = block[i + 1] = block[i + 2] = color;
                            block[i + 3] = 255;
                        }
                    }
                    tables[mode][value] = block;
                }
            }
            return tables;
        }

        private readonly byte[][] alphaRuns = new byte[3 * 65536][];

        private byte[] AlphaRun(byte value, byte alpha, int mode)
        {
            int key = mode * 65536 + value * 256 + alpha;
            var block = alphaRuns[key];
            if (block != null) return block;
            block = new byte[1024];
            byte color = (byte)(mode == 1 ? 0 : mode == 2 ? 255 : value);
            for (int i = 0; i < block.Length; i += 4)
            {
                block[i] = block[i + 1] = block[i + 2] = color;
                block[i + 3] = alpha;
            }
            alphaRuns[key] = block;
            return block;
        }

        public void Decode(int frame, byte[] pixels, int background)
        {
            int pos = offsets[frame];
            int end = frame + 1 < FrameCount ? offsets[frame + 1] - 4 : data.Length;
            int output = 0;
            int mode = Math.Max(0, Math.Min(2, background));
            var palette = runs[mode];
            while (pos < end && output < pixels.Length)
            {
                byte value = data[pos++];
                if (hasAlpha && pos >= end) throw new InvalidDataException("Invalid BAM pixel");
                byte alpha = hasAlpha ? data[pos++] : (byte)255;
                int run = 0, shift = 0;
                byte b;
                do
                {
                    if (pos >= end || shift > 28) throw new InvalidDataException("Invalid BAM run");
                    b = data[pos++];
                    run |= (b & 0x7f) << shift;
                    shift += 7;
                } while ((b & 0x80) != 0);
                if (run <= 0 || run > (pixels.Length - output) / 4)
                    throw new InvalidDataException("Invalid BAM frame size");
                int bytes = run * 4;
                byte[] block = hasAlpha ? AlphaRun(value, alpha, mode) : palette[value];
                while (bytes > 0)
                {
                    int count = Math.Min(bytes, block.Length);
                    Buffer.BlockCopy(block, 0, pixels, output, count);
                    output += count;
                    bytes -= count;
                }
            }
            if (output != pixels.Length) throw new InvalidDataException("Incomplete BAM frame");
        }
    }
}
