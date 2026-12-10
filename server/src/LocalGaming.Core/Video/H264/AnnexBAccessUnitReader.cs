namespace LocalGaming.Core.Video.H264;

/// <summary>
/// Splits a raw H.264 Annex B byte stream into access units (frames).
/// Relies on every access unit starting with an AUD NAL (type 9), which the encoder
/// pipeline guarantees with the <c>h264_metadata=aud=insert</c> bitstream filter.
/// </summary>
/// <remarks>
/// From the bytes alone, an access unit is only known to be complete when the next AUD arrives,
/// which costs one frame of latency (~16 ms at 60 fps). When the caller knows more (the producer
/// wrote a whole frame and nothing else is waiting), it calls <see cref="TryCompleteCurrent"/> to
/// emit the frame right away; the next AUD then just starts the next frame.
/// </remarks>
public sealed class AnnexBAccessUnitReader
{
    private const int NalTypeIdr = 5;
    private const int NalTypeAud = 9;

    private byte[] _buffer = new byte[1 << 20];
    private int _length;
    private int _scanFrom;
    private bool _currentHasIdr;
    private bool _currentHasSlice;
    private bool _sawFirstAud;

    /// <summary>
    /// Bytes that arrived after a frame was completed early but before the next AUD: the early
    /// completion was wrong and the frame went out cut. Should stay 0; logged by the caller.
    /// </summary>
    public long LateBytes { get; private set; }

    /// <summary>Appends bytes and returns every access unit that became complete.</summary>
    public IReadOnlyList<(byte[] Data, bool IsKeyFrame)> Push(ReadOnlySpan<byte> data)
    {
        EnsureCapacity(_length + data.Length);
        data.CopyTo(_buffer.AsSpan(_length));
        _length += data.Length;

        List<(byte[] Data, bool IsKeyFrame)>? completed = null;
        var i = _scanFrom;

        // A start code is 00 00 01 followed by the NAL header byte.
        while (i + 3 < _length)
        {
            if (_buffer[i] != 0 || _buffer[i + 1] != 0 || _buffer[i + 2] != 1)
            {
                i++;
                continue;
            }

            var nalType = _buffer[i + 3] & 0x1F;
            if (nalType == NalTypeAud)
            {
                if (_sawFirstAud && _currentHasSlice)
                {
                    completed ??= [];
                    completed.Add((_buffer.AsSpan(0, i).ToArray(), _currentHasIdr));
                }
                else if (_sawFirstAud)
                {
                    // Only the zero of a 4-byte start code is expected here (after an early completion).
                    LateBytes += CountNonZero(_buffer.AsSpan(0, i));
                }

                // Anything before the first AUD is a partial frame: drop it.
                Shift(i);
                i = 0;
                _sawFirstAud = true;
                _currentHasIdr = false;
                _currentHasSlice = false;
            }
            else if (nalType is >= 1 and <= NalTypeIdr)
            {
                // Coded slice (the picture itself); type 5 = IDR, a key frame.
                _currentHasSlice = true;
                _currentHasIdr |= nalType == NalTypeIdr;
            }

            i += 3;
        }

        _scanFrom = Math.Max(0, i);
        return completed ?? (IReadOnlyList<(byte[], bool)>)[];
    }

    /// <summary>
    /// Emits the current access unit now, if it has a picture. Call only when the producer is known
    /// to have finished writing it (see the FFmpeg reader).
    /// </summary>
    public bool TryCompleteCurrent(out (byte[] Data, bool IsKeyFrame) frame)
    {
        // The scan stops 3 bytes short of the end; those bytes cannot hold a NAL header yet.
        if (!_sawFirstAud || !_currentHasSlice)
        {
            frame = default;
            return false;
        }

        frame = (_buffer.AsSpan(0, _length).ToArray(), _currentHasIdr);
        _length = 0;
        _scanFrom = 0;
        _currentHasIdr = false;
        _currentHasSlice = false;
        return true;
    }

    private static int CountNonZero(ReadOnlySpan<byte> bytes)
    {
        var count = 0;
        foreach (var b in bytes)
        {
            if (b != 0)
            {
                count++;
            }
        }

        return count;
    }

    private void Shift(int offset)
    {
        if (offset == 0)
        {
            return;
        }

        Buffer.BlockCopy(_buffer, offset, _buffer, 0, _length - offset);
        _length -= offset;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _buffer.Length)
        {
            return;
        }

        Array.Resize(ref _buffer, Math.Max(required, _buffer.Length * 2));
    }
}
