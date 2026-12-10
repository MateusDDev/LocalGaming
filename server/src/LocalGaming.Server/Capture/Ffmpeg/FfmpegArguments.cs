using System.Globalization;

namespace LocalGaming.Server.Capture.Ffmpeg;

/// <summary>
/// Builds the FFmpeg command line: Desktop Duplication capture → H.264 encode → raw Annex B on stdout.
/// Every flag here is about latency or about the shape of the bitstream the reader expects.
/// </summary>
public static class FfmpegArguments
{
    public static IReadOnlyList<string> Build(FfmpegOptions options)
    {
        var fps = options.Framerate.ToString(CultureInfo.InvariantCulture);
        var bitrate = $"{options.BitrateKbps}k";
        var bufferSize = $"{Math.Max(1, options.BitrateKbps * Math.Max(1, options.RateBufferFrames) / Math.Max(1, options.Framerate))}k";
        var gop = options.KeyFrameIntervalFrames.ToString(CultureInfo.InvariantCulture);
        var hardwareFrames = IsGpuEncoder(options.Encoder);

        var filter = $"ddagrab=output_idx={options.MonitorIndex}:framerate={fps}";
        if (!string.IsNullOrWhiteSpace(options.OutputSize))
        {
            var size = options.OutputSize.Split('x');
            // On the GPU. AMD: AMF's own scaler (scale_d3d11 fails to create its texture next to ddagrab
            // on the RX 6600, tested with FFmpeg 9.1). Others: scale_d3d11, not tested on that hardware.
            filter += options.Encoder == "h264_amf"
                ? $",vpp_amf=w={size[0]}:h={size[1]}"
                : $",scale_d3d11=width={size[0]}:height={size[1]}:format=nv12";
        }

        if (!hardwareFrames)
        {
            // CPU encoders need the frame copied out of the GPU.
            filter += ",hwdownload,format=bgra";
        }

        List<string> args =
        [
            "-hide_banner", "-loglevel", "warning", "-nostdin",
        ];

        if (hardwareFrames)
        {
            // Keeps the captured texture on the GPU all the way into the encoder (zero copy).
            args.AddRange(["-init_hw_device", "d3d11va"]);
        }

        args.AddRange(["-filter_complex", filter]);
        args.AddRange(EncoderArguments(options.Encoder, bitrate, bufferSize, gop));
        args.AddRange(
        [
            // No B-frames: every frame can be shown as soon as it arrives.
            "-bf", "0",
            // SPS/PPS before every key frame (late joiners) and an AUD at the start of every frame (frame splitting).
            "-bsf:v", "dump_extra=freq=keyframe,h264_metadata=aud=insert",
            "-flush_packets", "1",
            // Each frame goes out in a single write to the pipe (no 32 KB chunks): when the pipe is
            // empty right after a read, the frame is complete. Saves waiting for the next frame.
            "-avioflags", "direct",
            "-f", "h264", "pipe:1",
        ]);

        return args;
    }

    private static bool IsGpuEncoder(string encoder) => encoder is "h264_amf" or "h264_nvenc" or "h264_qsv";

    private static IEnumerable<string> EncoderArguments(string encoder, string bitrate, string bufferSize, string gop) => encoder switch
    {
        "h264_amf" =>
        [
            "-c:v", "h264_amf", "-usage", "ultralowlatency", "-profile:v", "constrained_baseline",
            "-rc", "cbr", "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", bufferSize,
            // Hold the buffer limit strictly (caps key frames), without padding small frames with filler bytes.
            "-enforce_hrd", "1", "-filler_data", "0",
            "-g", gop, "-forced_idr", "1", "-async_depth", "1", "-aud", "0",
        ],
        "h264_nvenc" =>
        [
            "-c:v", "h264_nvenc", "-preset", "p1", "-tune", "ull", "-profile:v", "baseline",
            "-rc", "cbr", "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", bufferSize,
            "-g", gop, "-forced-idr", "1", "-delay", "0", "-zerolatency", "1",
        ],
        "h264_qsv" =>
        [
            "-c:v", "h264_qsv", "-preset", "veryfast", "-profile:v", "baseline", "-low_power", "1",
            "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", bufferSize, "-g", gop, "-async_depth", "1",
        ],
        "libx264" =>
        [
            "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-profile:v", "baseline",
            "-pix_fmt", "yuv420p", "-b:v", bitrate, "-maxrate", bitrate, "-bufsize", bufferSize, "-g", gop,
        ],
        _ => throw new InvalidOperationException($"Unsupported encoder '{encoder}'."),
    };
}
