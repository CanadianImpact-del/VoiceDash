namespace VoiceDash.Core;

/// <summary>
/// Makes speech faster or slower without changing its pitch, for voices that can't do it themselves. Works on sound as it
/// arrives: short stretches are laid over each other where they fit best.
/// </summary>
public sealed class TimeStretch(double speed, int rate)
{
    private readonly int _frame = rate / 40, _overlap = rate / 125, _search = rate / 125;
    private readonly List<float> _input = [];
    private double _next;
    private float[]? _tail;

    /// <param name="last">Nothing comes after this.</param>
    public float[] Push(ReadOnlySpan<float> samples, bool last = false)
    {
        if (Math.Abs(speed - 1) < 0.01) return samples.ToArray();
        _input.AddRange(samples);
        var output = new List<float>();
        while ((int)_next + _search + _frame + _overlap <= _input.Count)
        {
            int at = (int)_next;
            if (_tail is { } tail)
            {
                at = Fit(tail, at);
                for (int i = 0; i < _overlap; i++) output.Add(tail[i] + (_input[at + i] - tail[i]) * i / _overlap);
            }
            else for (int i = 0; i < _overlap; i++) output.Add(_input[at + i]);
            for (int i = _overlap; i < _frame; i++) output.Add(_input[at + i]);
            _tail = [.. _input.GetRange(at + _frame, _overlap)];
            _next += _frame * speed;
        }
        if (last)
        {
            int from = Math.Min(_input.Count, (int)_next);
            if (_tail is { } tail) for (int i = 0; i < _overlap && from + i < _input.Count; i++) output.Add(tail[i] + (_input[from + i] - tail[i]) * i / _overlap);
            for (int i = from + (_tail is null ? 0 : _overlap); i < _input.Count; i++) output.Add(_input[i]);
            _input.Clear(); _next = 0; _tail = null;
        }
        else if (_next > rate)
        {
            int done = (int)_next - _search;
            _input.RemoveRange(0, done);
            _next -= done;
        }
        return [.. output];
    }

    private int Fit(float[] tail, int around)
    {
        int best = around;
        double bestScore = double.NegativeInfinity;
        for (int at = Math.Max(0, around - _search); at <= around + _search; at += 2)
        {
            double dot = 0, energy = 1e-9;
            for (int i = 0; i < _overlap; i += 2) { double x = _input[at + i]; dot += x * tail[i]; energy += x * x; }
            var score = dot / Math.Sqrt(energy);
            if (score > bestScore) (bestScore, best) = (score, at);
        }
        return best;
    }
}
