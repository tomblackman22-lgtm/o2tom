namespace O2Tom.Core;

/// <summary>Runtime state of one chart note during play.</summary>
public enum NoteState
{
    NotJudged,
    /// <summary>LN only: head judged non-MISS, currently held, awaiting tail.</summary>
    Holding,
    /// <summary>Judged and finished (rendering may keep drawing it briefly).</summary>
    Done,
}

public sealed class PlayNote
{
    public required ChartNote Chart { get; init; }
    public NoteState State { get; set; } = NoteState.NotJudged;
    /// <summary>Tier awarded at the head (taps: the only tier; LNs: head tier).</summary>
    public JudgementTier? HeadTier { get; set; }
    public JudgementTier? TailTier { get; set; }
}

public readonly record struct JudgeEvent(
    int Column,
    JudgementTier Tier,
    /// <summary>Signed ms delta press−note (negative = early). NaN for sweep MISSes (no press).</summary>
    double DeltaMs,
    bool IsLnTail,
    double SongTimeMs,
    /// <summary>Chart time of the judged edge (head T or tail T) — joins the record back to the
    /// exact chart note for pattern analytics.</summary>
    double NoteTimeMs);

/// <summary>
/// The judgement core: per-column note queues, press/release handling, and the per-frame miss
/// sweep — a faithful port of open2jam's check_keyboard/check_judgment flow
/// (docs/o2jam-behaviour.md §1.4, §5). No Godot dependency; the client feeds it song-time.
/// </summary>
public sealed class JudgeEngine
{
    public const int Columns = 7;

    private readonly IJudge _judge;
    private readonly ScoreState _score;
    private readonly List<PlayNote>[] _columns;
    private readonly int[] _cursor = new int[Columns];
    private readonly PlayNote?[] _holding = new PlayNote?[Columns];

    /// <summary>Shared zero-event result — callers iterate immediately and never mutate it.</summary>
    private static readonly List<JudgeEvent> Empty = new();

    public IReadOnlyList<PlayNote> AllNotes { get; }
    public ScoreState Score => _score;

    public JudgeEngine(Chart chart, IJudge judge, ScoreState score)
    {
        _judge = judge;
        _score = score;
        _columns = new List<PlayNote>[Columns];
        for (int i = 0; i < Columns; i++) _columns[i] = new List<PlayNote>();
        var all = new List<PlayNote>(chart.Notes.Count);
        foreach (ChartNote n in chart.Notes)
        {
            var pn = new PlayNote { Chart = n };
            _columns[n.Col].Add(pn);
            all.Add(pn);
        }
        AllNotes = all;
    }

    /// <summary>Earliest un-judged (or holding) note in the column, like open2jam's nextNoteKey.</summary>
    private PlayNote? NextNote(int col)
    {
        List<PlayNote> list = _columns[col];
        while (_cursor[col] < list.Count && list[_cursor[col]].State == NoteState.Done)
            _cursor[col]++;
        return _cursor[col] < list.Count ? list[_cursor[col]] : null;
    }

    /// <summary>Upcoming note in a column without consuming it (keysound lookup on press).</summary>
    public PlayNote? PeekNext(int col) => NextNote(col);

    /// <summary>
    /// Key press. Returns the judgement event, or null when the press did not consume a note
    /// (empty column or outside the accept gate — an "extra" press, no penalty, per §1.4).
    /// </summary>
    public JudgeEvent? Press(int col, double songTimeMs)
    {
        PlayNote? note = NextNote(col);
        if (note is null || note.State == NoteState.Holding) return null;

        double hit = _judge.CalculateHit(note.Chart.T, songTimeMs);
        if (!_judge.Accept(hit)) return null; // too early — leave the note alone

        JudgementTier tier = _score.Apply(_judge.Judge(hit));
        double delta = songTimeMs - note.Chart.T;

        if (note.Chart.IsLong && tier != JudgementTier.Miss)
        {
            note.State = NoteState.Holding;
            note.HeadTier = tier;
            _holding[col] = note;
        }
        else
        {
            // tap, or LN head judged MISS (edge case: very late press) — whole note done, tail never judged
            note.State = NoteState.Done;
            note.HeadTier = tier;
        }
        return new JudgeEvent(col, tier, delta, IsLnTail: false, songTimeMs, note.Chart.T);
    }

    /// <summary>
    /// Key release. Judges the LN tail against the release instant with the full windows —
    /// early release is judged by how early, not auto-MISS (§5.3).
    /// </summary>
    public JudgeEvent? Release(int col, double songTimeMs)
    {
        PlayNote? note = _holding[col];
        _holding[col] = null;
        if (note is null || note.State != NoteState.Holding) return null;

        double hit = _judge.CalculateHit(note.Chart.TailT, songTimeMs);
        JudgementTier tier = _score.Apply(_judge.Judge(hit));
        note.State = NoteState.Done;
        note.TailTier = tier;
        return new JudgeEvent(col, tier, songTimeMs - note.Chart.TailT, IsLnTail: true, songTimeMs, note.Chart.TailT);
    }

    /// <summary>
    /// Per-frame sweep: un-pressed notes past the BAD window become MISS (skipped LN = ONE miss,
    /// §5.2); held LNs past the tail window get a tail MISS (§5.4).
    /// </summary>
    public List<JudgeEvent> Sweep(double songTimeMs)
    {
        List<JudgeEvent>? events = null; // lazily allocated — most frames produce zero events
        for (int col = 0; col < Columns; col++)
        {
            PlayNote? note;
            while ((note = NextNote(col)) is not null)
            {
                if (note.State == NoteState.Holding)
                {
                    double tailHit = _judge.CalculateHit(note.Chart.TailT, songTimeMs);
                    if (_judge.Missed(tailHit))
                    {
                        JudgementTier tier = _score.Apply(JudgementTier.Miss);
                        note.State = NoteState.Done;
                        note.TailTier = tier;
                        _holding[col] = null;
                        (events ??= new List<JudgeEvent>(4)).Add(new JudgeEvent(col, tier, double.NaN, IsLnTail: true, songTimeMs, note.Chart.TailT));
                        continue;
                    }
                    break;
                }

                double hit = _judge.CalculateHit(note.Chart.T, songTimeMs);
                if (_judge.Missed(hit))
                {
                    JudgementTier tier = _score.Apply(JudgementTier.Miss);
                    note.State = NoteState.Done; // LN head miss kills the whole note — one MISS
                    note.HeadTier = tier;
                    (events ??= new List<JudgeEvent>(4)).Add(new JudgeEvent(col, tier, double.NaN, IsLnTail: false, songTimeMs, note.Chart.T));
                    continue;
                }
                break;
            }
        }
        return events ?? Empty;
    }

    /// <summary>All notes resolved (for end-of-song detection).</summary>
    public bool Finished
    {
        get
        {
            for (int col = 0; col < Columns; col++)
                if (NextNote(col) is not null) return false;
            return true;
        }
    }
}
