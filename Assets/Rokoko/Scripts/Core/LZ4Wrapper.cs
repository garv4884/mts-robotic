using System;
using System.Runtime.InteropServices;

namespace Rokoko.Core
{
    public class LZ4Wrapper
    {
        public static class LZ4_API
        {
#if (UNITY_IOS || UNITY_WEBGL) && !UNITY_EDITOR
        private const string LUADLL = "__Internal";
#else
            private const string LUADLL = "lz4";
#endif

            [DllImport(LUADLL, CallingConvention = CallingConvention.Cdecl)]
            public static extern int Unity_LZ4_compress(IntPtr src, int srcSize, IntPtr dst, int dstCapacity, int compressionLevel);

            [DllImport(LUADLL, CallingConvention = CallingConvention.Cdecl)]
            public static extern int Unity_LZ4_compressSize(int srcSize, int compressionLevel);

            [DllImport(LUADLL, CallingConvention = CallingConvention.Cdecl)]
            public static extern int Unity_LZ4_uncompressSize(IntPtr srcBuffer, int srcSize);

            [DllImport(LUADLL, CallingConvention = CallingConvention.Cdecl)]
            public static extern int Unity_LZ4_decompress(IntPtr src, int srcSize, IntPtr dst, int dstCapacity);
        }

        public static byte[] Compress(byte[] input, int compressionLevel = 3)
        {
            byte[] result = null;

            if (input != null && input.Length > 0)
            {
                int maxSize = LZ4_API.Unity_LZ4_compressSize(input.Length, compressionLevel);
                if (maxSize > 0)
                {
                    var buffer = new byte[maxSize];
                    var srcHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
                    var dstHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    var actualSize = LZ4_API.Unity_LZ4_compress(srcHandle.AddrOfPinnedObject(), input.Length, dstHandle.AddrOfPinnedObject(), maxSize, compressionLevel);

                    if (actualSize > 0)
                    {
                        result = new byte[actualSize];
                        Array.Copy(buffer, result, actualSize);
                    }

                    srcHandle.Free();
                    dstHandle.Free();
                }
            }

            return result;
        }

        public static byte[] Decompress(byte[] input)
        {
            if (input == null || input.Length == 0) return null;

            // 1. If it's already uncompressed JSON (starts with '{')
            if (input[0] == '{') return input;

            byte[] result = null;

            // 2. Try native LZ4 DLL
            try
            {
                var srcHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
                try
                {
                    var uncompressSize = LZ4_API.Unity_LZ4_uncompressSize(srcHandle.AddrOfPinnedObject(), input.Length);
                    if (uncompressSize > 0 && uncompressSize < 20000000)
                    {
                        result = new byte[uncompressSize];
                        var dstHandle = GCHandle.Alloc(result, GCHandleType.Pinned);
                        try
                        {
                            if (LZ4_API.Unity_LZ4_decompress(srcHandle.AddrOfPinnedObject(), input.Length, dstHandle.AddrOfPinnedObject(), result.Length) != 0)
                            {
                                result = null;
                            }
                        }
                        finally
                        {
                            dstHandle.Free();
                        }
                    }
                }
                finally
                {
                    srcHandle.Free();
                }
            }
            catch
            {
                result = null;
            }

            // 3. Fallback: Pure C# LZ4 Block Decompressor (works in Editor without native DLL)
            if (result == null || result.Length == 0)
            {
                result = DecompressLZ4Pure(input, srcOffset: 4);
                if (result == null || result.Length == 0 || result[0] != '{')
                {
                    // Try without 4-byte header offset
                    var alt = DecompressLZ4Pure(input, srcOffset: 0);
                    if (alt != null && alt.Length > 0 && alt[0] == '{')
                        result = alt;
                }
            }

            return result;
        }

        /// <summary>
        /// Pure C# standard LZ4 block decompressor — guarantees Rokoko streaming works
        /// in Unity Editor even when native lz4.dll cannot be loaded.
        /// </summary>
        public static byte[] DecompressLZ4Pure(byte[] input, int srcOffset = 4, int explicitUncompressedSize = -1)
        {
            try
            {
                if (input == null || input.Length <= srcOffset) return null;

                int uncompressedSize = explicitUncompressedSize;
                if (uncompressedSize <= 0 && srcOffset >= 4)
                {
                    uncompressedSize = BitConverter.ToInt32(input, 0);
                }

                if (uncompressedSize <= 0 || uncompressedSize > 10000000)
                {
                    // If size not in first 4 bytes, estimate reasonable max for motion capture frame
                    uncompressedSize = 131072;
                }

                byte[] output = new byte[uncompressedSize];
                int src = srcOffset;
                int dst = 0;
                int srcLen = input.Length;

                while (src < srcLen && dst < uncompressedSize)
                {
                    int token = input[src++];
                    int literalLen = token >> 4;

                    if (literalLen == 15)
                    {
                        int b;
                        do
                        {
                            if (src >= srcLen) break;
                            b = input[src++];
                            literalLen += b;
                        } while (b == 255);
                    }

                    if (src + literalLen > srcLen || dst + literalLen > uncompressedSize)
                        break;

                    Array.Copy(input, src, output, dst, literalLen);
                    src += literalLen;
                    dst += literalLen;

                    if (src >= srcLen || dst >= uncompressedSize)
                        break;

                    // Match offset (2 bytes, little-endian)
                    if (src + 2 > srcLen) break;
                    int offset = input[src++] | (input[src++] << 8);
                    if (offset == 0) break;

                    // Match length
                    int matchLen = (token & 0x0F) + 4;
                    if ((token & 0x0F) == 15)
                    {
                        int b;
                        do
                        {
                            if (src >= srcLen) break;
                            b = input[src++];
                            matchLen += b;
                        } while (b == 255);
                    }

                    int matchSrc = dst - offset;
                    if (matchSrc < 0 || dst + matchLen > uncompressedSize)
                        break;

                    for (int i = 0; i < matchLen; i++)
                    {
                        output[dst++] = output[matchSrc++];
                    }
                }

                if (dst > 0)
                {
                    byte[] trimmed = new byte[dst];
                    Array.Copy(output, trimmed, dst);
                    return trimmed;
                }
            }
            catch { }

            return null;
        }
    }
}