using System;
using System.IO;
using System.Text;

namespace SoundReplacer
{
    /// <summary>Decodes uncompressed WAV: 8, 16, 24 bit PCM and 32 bit float.</summary>
    public sealed class WavFile
    {
        public int Channels { get; private set; }
        public int Rate { get; private set; }
        public float[] Samples { get; private set; }

        public int Frames => Samples.Length / Channels;
        public float Seconds => (float)Frames / Rate;

        public static WavFile Load(string path) => Parse(File.ReadAllBytes(path));

        public static WavFile Parse(byte[] bytes)
        {
            if (bytes.Length < 12 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" || Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
            {
                throw new InvalidDataException("this is not a WAV file (renaming an MP3 does not convert it)");
            }

            int format = 0, channels = 0, rate = 0, bits = 0;
            for (long at = 12; at + 8 <= bytes.Length;)
            {
                var id = Encoding.ASCII.GetString(bytes, (int)at, 4);
                long size = BitConverter.ToUInt32(bytes, (int)at + 4);
                var body = (int)at + 8;
                if (id == "fmt ")
                {
                    if (size < 16 || body + size > bytes.Length)
                    {
                        throw new InvalidDataException("damaged header");
                    }
                    format = BitConverter.ToUInt16(bytes, body);
                    channels = BitConverter.ToUInt16(bytes, body + 2);
                    rate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToUInt16(bytes, body + 14);
                    if (format == 0xFFFE && size >= 26)
                    {
                        format = BitConverter.ToUInt16(bytes, body + 24); // extensible: the real format is further on
                    }
                }
                else if (id == "data")
                {
                    var pcm = format == 1 && (bits == 8 || bits == 16 || bits == 24);
                    var real = format == 3 && bits == 32;
                    if (!pcm && !real)
                    {
                        throw new InvalidDataException($"unsupported WAV type (format {format}, {bits} bit); save it as 16-bit PCM");
                    }
                    if (channels < 1 || channels > 2 || rate < 8000 || rate > 192000)
                    {
                        throw new InvalidDataException($"unsupported WAV ({channels} channels, {rate} Hz); use mono or stereo at 44100 Hz");
                    }

                    // Programs that stream their output leave the size blank, so never read past the file.
                    var width = bits / 8;
                    var length = Math.Min(size, bytes.Length - body);
                    var samples = new float[length / (channels * width) * channels];
                    if (samples.Length == 0)
                    {
                        break;
                    }
                    for (var i = 0; i < samples.Length; i++)
                    {
                        var p = body + i * width;
                        samples[i] = bits switch
                        {
                            8 => (bytes[p] - 128) / 128f,
                            16 => BitConverter.ToInt16(bytes, p) / 32768f,
                            24 => ((bytes[p] << 8 | bytes[p + 1] << 16 | bytes[p + 2] << 24) >> 8) / 8388608f,
                            _ => BitConverter.ToSingle(bytes, p)
                        };
                    }
                    return new WavFile { Channels = channels, Rate = rate, Samples = samples };
                }
                at = body + size + (size & 1);
            }
            throw new InvalidDataException("it contains no sound");
        }
    }
}
