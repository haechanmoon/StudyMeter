using Microsoft.ML.OnnxRuntime;

namespace StudyMeter;

// Only invoked on a face miss. The embedded landscape selfie model predicts
// person pixels, not identity or pose. Require a broad, continuous torso in
// the near field rather than treating any person pixel as a seated user.
internal static class UpperBodyDetector
{
    const int Width = 256, Height = 144, Plane = Width * Height;

    // Argb32 video frames are packed BGRA on Windows. Use four samples per
    // output pixel and the model's 0..1 planar RGB input convention.
    internal static float[] Prepare(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length != checked(width * height * 4))
            throw new ArgumentException("Expected packed BGRA pixels.");
        var input = new float[Plane * 3];
        for (int y = 0; y < Height; y++)
        {
            int top = (4 * y + 1) * height / (4 * Height) * width;
            int bottom = (4 * y + 3) * height / (4 * Height) * width;
            for (int x = 0; x < Width; x++)
            {
                int left = (4 * x + 1) * width / (4 * Width);
                int right = (4 * x + 3) * width / (4 * Width);
                for (int c = 0; c < 3; c++)
                {
                    int sum = bgra[(top + left) * 4 + c] + bgra[(top + right) * 4 + c]
                        + bgra[(bottom + left) * 4 + c] + bgra[(bottom + right) * 4 + c];
                    input[(2 - c) * Plane + y * Width + x] = sum / 1020f;
                }
            }
        }
        return input;
    }

    internal static bool Detect(float[] input, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        OrtEnv.Instance().DisableTelemetryEvents();
        using var source = typeof(UpperBodyDetector).Assembly.GetManifestResourceStream("StudyMeter.Presence.Model")
            ?? throw new InvalidOperationException("Missing presence model.");
        var model = new byte[source.Length];
        source.ReadExactly(model);
        // Short-lived session, one CPU worker. Don't retain image tensors
        // between samples or keep an idle thread pool running.
        using var options = new SessionOptions
        {
            IntraOpNumThreads = 1, InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
        };
        using var session = new InferenceSession(model, options);
        using var pixels = OrtValue.CreateTensorValueFromMemory(input, [1, 3, Height, Width]);
        using var run = new RunOptions();
        using var stop = cancel.Register(() => run.Terminate = true);
        cancel.ThrowIfCancellationRequested();
        using var outputs = session.Run(run, ["pixel_values"], [pixels], ["alphas"]);
        cancel.ThrowIfCancellationRequested();
        return HasTorso(outputs.Single().GetTensorDataAsSpan<float>());
    }

    // Keep a rolling count over 36 rows. Each of at least 48 adjacent
    // columns must contain strong foreground in at least 30 of those rows.
    // Reject thin arms, isolated edge clusters and distant people.
    static bool HasTorso(ReadOnlySpan<float> mask)
    {
        if (mask.Length != Plane) throw new InvalidDataException("Unexpected mask shape.");
        const float threshold = .8f;
        int area = 0;
        foreach (var value in mask)
            if (value >= threshold) area++;
        if (area < Plane * .15 || area > Plane * .98) return false;

        Span<int> counts = stackalloc int[Width];
        counts.Clear();
        const int rows = 36;
        for (int y = Height / 2 - rows; y < Height; y++)
        {
            int span = 0;
            for (int x = 0; x < Width; x++)
            {
                if (mask[y * Width + x] >= threshold) counts[x]++;
                if (y >= Height / 2 && mask[(y - rows) * Width + x] >= threshold) counts[x]--;
                span = counts[x] >= 30 ? span + 1 : 0;
                if (y >= Height / 2 && span >= 48 && x >= Width / 4 && x - span < 3 * Width / 4)
                    return true;
            }
        }
        return false;
    }

    // Exercise the actual packaged runtime without opening a camera.
    internal static bool Check()
    {
        var blank = Prepare(new byte[640 * 360 * 4], 640, 360);
        if (Detect(blank, CancellationToken.None)) return false;
        var mask = new float[Plane];
        bool Accepts(int left, int top, int width, int height, float confidence = 1)
        {
            Array.Clear(mask);
            for (int y = top; y < top + height; y++)
                mask.AsSpan(y * Width + left, width).Fill(confidence);
            return HasTorso(mask);
        }
        return Accepts(68, 48, 120, 96) && Accepts(160, 62, 96, 82)
            && !Accepts(0, 0, Width, Height) && !Accepts(0, 20, 58, 124)
            && !Accepts(110, 12, 44, 132) && !Accepts(0, 100, 240, 26)
            && !Accepts(80, 48, 96, 96, .5f) && !Accepts(120, 86, 60, 50);
    }
}
