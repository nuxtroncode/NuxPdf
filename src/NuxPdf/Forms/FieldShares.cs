using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// What fields share is read once while a form is flattened or a field is set, as nothing of it changes between: a file can
/// have thousands of fields that name one long list.
/// </summary>
internal sealed class FieldShares(int entries, bool setting)
{
    /// <summary>The options read, by the array of the file that has them (/Opt).</summary>
    public readonly Dictionary<PdfArray, OptionList> Options = new(ReferenceEqualityComparer.Instance);
    /// <summary>The values of choice fields, by a short text or else by the object of the file (/V).</summary>
    public readonly Dictionary<object, ChosenValues> Values = new();
    /// <summary>The options that stand for the values of a field, with a list of positions (/I) or without one, which is every option that stands for one; null where that list does not agree with them.</summary>
    public readonly Dictionary<(OptionList Options, ChosenValues Values, PdfArray? Positions), PickedOptions?> Picked = new();
    /// <summary>
    /// The positions of the chosen options (/I), sorted and each once. They are numbers that the file chose: in a set, which
    /// keeps a number by its own value, a file can have them all fall together.
    /// </summary>
    public readonly Dictionary<PdfArray, int[]> Positions = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many entries the form has.</summary>
    public int Entries => entries;
    /// <summary>Whether a field is set, and not the form flattened.</summary>
    public bool Setting => setting;

    /// <summary>What was drawn of long texts.</summary>
    public DrawnTexts Drawn { get; private set; } = new();

    /// <summary>What follows draws again what was tried before, which does not count.</summary>
    public void DrawAnew() => Drawn = new();
}

/// <summary>
/// Counts the characters of texts that are drawn in more than one place. The first time costs no more than the text weighs
/// in the file. After that each place costs the whole text again, and a small file can have it in many thousands.
/// </summary>
internal sealed class DrawnTexts
{
    /// <summary>So many characters may be drawn again, and so many more for each entry of the form.</summary>
    public const long MostAgain = 20_000_000, MoreForEachEntry = 100;

    private readonly HashSet<object> _once = new(ReferenceEqualityComparer.Instance);
    private long _again;

    /// <summary>Whether a text may be drawn. <paramref name="again"/> says that it is counted, as it was drawn before.</summary>
    public bool May(object source, long length, int entries, out bool again)
    {
        again = !_once.Add(source);
        if (!again) return true;
        if (_again > MostAgain + MoreForEachEntry * entries) return false;
        _again += length;
        return true;
    }

    /// <summary>A text that is counted was gone through once more, to wrap it at another size.</summary>
    public void Again(long length) => _again += length;
}

/// <summary>The values of a choice field: one, or those of a list that takes several.</summary>
internal sealed class ChosenValues(List<string> texts)
{
    private HashSet<string>? _set;
    private OptionList? _asOptions;

    public List<string> Texts => texts;
    public HashSet<string> Set => _set ??= texts.Count == 1 ? new(texts, StringComparer.Ordinal) : new(texts.Distinct(ReferenceEqualityComparer.Instance).Cast<string>(), StringComparer.Ordinal);

    private OptionList Made()
    {
        var options = new OptionList { Repeats = texts.Count > 1 && texts.Exists(text => text.Length > TextsOnce.Long) };
        foreach (string value in texts) options.Add((value, value));
        return options;
    }

    /// <summary>What a field that has no options shows: its values.</summary>
    public OptionList AsOptions => _asOptions ??= Made();
}

/// <summary>Which options are chosen, with the first and the last of them, or 0 where there is none.</summary>
internal sealed class PickedOptions(int[] places)
{
    public bool Contains(int place) => Array.BinarySearch(places, place) >= 0;
    public int First { get; } = places.Length > 0 ? places[0] : 0;
    public int Last { get; } = places.Length > 0 ? places[^1] : 0;
}

/// <summary>The options of a choice field in order: the value each stands for and the text it shows.</summary>
internal sealed class OptionList : List<(string? Export, string Display)>
{
    // Where each value is, once the list was looked through a few times: most lists are of one field.
    private const int LookedThrough = 3;
    private int _looks;
    private Dictionary<string, List<int>>? _places;
    private bool? _hasOther;

    /// <summary>
    /// Whether a long text is that of several options, as one object. Then it is the same string in each, and no work is done
    /// for each option that grows with the text: a file of a kilobyte can name one text in tens of thousands.
    /// </summary>
    public bool Repeats { get; set; }

    /// <summary>The values of the options in order, each string once where long ones repeat.</summary>
    public IEnumerable<string> Values() => Once(this.Select(option => option.Export).OfType<string>());

    private IReadOnlyList<string>? _offered;

    /// <summary>The values as a program gets them, each once.</summary>
    public IReadOnlyList<string> Offered => _offered ??= Values().Distinct(StringComparer.Ordinal).ToList().AsReadOnly();

    private int[]? _numbers;

    /// <summary>How many different values the options at some places have, which are all text.</summary>
    public int ValuesAt(int[] places)
    {
        if (places.Length == 1) return 1;
        // Each option has the number of its value, so that a long text is looked at once and not for each field.
        if (_numbers is null)
        {
            var byValue = new Dictionary<string, int>(StringComparer.Ordinal);
            var met = new Dictionary<string, int>(ReferenceEqualityComparer.Instance);
            _numbers = new int[Count];
            for (int i = 0; i < Count; i++)
            {
                if (this[i].Export is not { } value) continue;
                if (!met.TryGetValue(value, out int number))
                {
                    if (!byValue.TryGetValue(value, out number)) byValue[value] = number = byValue.Count;
                    met[value] = number;
                }
                _numbers[i] = number;
            }
        }
        return places.Select(i => _numbers[i]).Distinct().Count();
    }

    private IEnumerable<string> Once(IEnumerable<string> values) => Repeats ? values.Distinct(ReferenceEqualityComparer.Instance).Cast<string>() : values;

    /// <summary>Whether one of them is not text.</summary>
    public bool HasOther => _hasOther ??= Exists(option => option.Export is null);

    private Dictionary<string, List<int>>? Places()
    {
        if (_places is not null || !Repeats && ++_looks <= LookedThrough) return _places;
        _places = new(StringComparer.Ordinal);
        var met = Repeats ? new Dictionary<string, List<int>>(ReferenceEqualityComparer.Instance) : null;
        for (int i = 0; i < Count; i++)
        {
            if (this[i].Export is not { } value) continue;
            if (met is null || !met.TryGetValue(value, out var at))
            {
                if (!_places.TryGetValue(value, out at)) _places[value] = at = [];
                met?.Add(value, at);
            }
            at.Add(i);
        }
        return _places;
    }

    /// <summary>The place of the first option of a value, or null.</summary>
    public int? First(string value)
    {
        if (Places() is { } places) return places.TryGetValue(value, out var at) ? at[0] : null;
        int found = FindIndex(option => option.Export == value);
        return found < 0 ? null : found;
    }

    /// <summary>The places of all options of some values.</summary>
    public int[] All(HashSet<string> values) => (Repeats || values.Count <= Count) && Places() is { } places
        ? values.SelectMany(value => places.TryGetValue(value, out var at) ? at : (IEnumerable<int>)[]).Order().ToArray()
        : Enumerable.Range(0, Count).Where(i => this[i].Export is { } value && values.Contains(value)).ToArray();
}

/// <summary>
/// The long lists of options that SetValue has read. They are read anew by each call, as a program can change them, until that
/// has come to far more than any form takes: thousands of fields that share a list of thousands. From then on a list is
/// known by what was read of it last.
/// </summary>
internal sealed class KnownOptions
{
    private const long Long = 20_000, MostReadAgain = 50_000_000;

    // With each list what it was made of, once it is to be read no more.
    private readonly Dictionary<PdfArray, (OptionList Options, Parts[]? Of)> _lists = new(ReferenceEqualityComparer.Instance);
    private long _readAgain;

    /// <summary>What was drawn of long texts that options have, by all calls together: the program gives each of them a short value.</summary>
    public readonly DrawnTexts Drawn = new();

    /// <summary>What an option is made of: the object in the list, and the two of a pair.</summary>
    private readonly record struct Parts(PdfObject Item, PdfObject? Export, PdfObject? Display)
    {
        public static Parts Of(PdfObject item)
        {
            item = item.Resolve();
            return item is PdfArray pair ? new(item, pair.Count > 0 ? pair[0] : null, pair.Count > 1 ? pair[1] : null) : new(item, null, null);
        }

        public bool Same(PdfObject item)
        {
            item = item.Resolve();
            if (!ReferenceEquals(item, Item)) return false;
            return item is not PdfArray pair || ReferenceEquals(pair.Count > 0 ? pair[0] : null, Export) && ReferenceEquals(pair.Count > 1 ? pair[1] : null, Display);
        }
    }

    /// <summary>
    /// What was read of a list, if it is not to be read again; else null. A program can change the list, so each object that the
    /// options were read from has to be there still.
    /// </summary>
    public OptionList? Of(PdfArray list)
    {
        if (_readAgain <= MostReadAgain || !_lists.TryGetValue(list, out var known) || known.Of is not { } parts || parts.Length != list.Count) return null;
        var items = list.Items;
        for (int i = 0; i < parts.Length; i++) if (!parts[i].Same(items[i])) return null;
        return known.Options;
    }

    /// <param name="list">The list.</param>
    /// <param name="options">What was read of it.</param>
    /// <param name="length">The characters of its texts, each counted once.</param>
    public void Keep(PdfArray list, OptionList options, long length)
    {
        long weight = 20L * options.Count + length;
        if (weight < Long) return;
        if (_lists.ContainsKey(list)) _readAgain += weight;
        _lists[list] = (options, _readAgain > MostReadAgain ? list.Items.Select(Parts.Of).ToArray() : null);
    }

    /// <summary>Every list is read anew.</summary>
    public void Forget()
    {
        _lists.Clear();
        _readAgain = 0;
    }
}

/// <summary>
/// The "on" states of buttons. Any number of buttons can share a list of drawings with thousands of states: what long lists
/// give is made once, and given again as long as the drawings have the same names. A program can change them.
/// </summary>
internal sealed class KnownStates
{
    private const int Long = 100;

    private sealed record Known(List<PdfDictionary> Of, List<string> Names, IReadOnlyList<string> States, HashSet<string> Set)
    {
        private StateTexts? _texts;
        public StateTexts Texts => _texts ??= new(null, States, () => (States, 0));
    }

    // By the first of the long dictionaries of drawings (/AP /N) of a field: all of its long ones, and the names they had.
    private readonly Dictionary<PdfDictionary, Known> _known = new(ReferenceEqualityComparer.Instance);

    /// <summary>The "on" states that widgets have a drawing for, each once, in the order they are met, and what their names say.</summary>
    public StateTexts Of(IEnumerable<PdfDictionary> widgets)
    {
        var met = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var lists = new List<PdfDictionary>();
        foreach (var w in widgets) if (w.GetDict("AP")?.Get("N") is PdfDictionary n && met.Add(n)) lists.Add(n);
        var known = lists.Exists(IsLong) ? Of(lists.FindAll(IsLong)) : null;
        if (known is not null && known.Of.Count == lists.Count) return known.Texts;
        var own = StatesOf(lists.FindAll(n => !IsLong(n))).States;
        if (known is null) return new(null, own, () => (own, 0));
        // The buttons of a group can have short lists of their own beside one that all groups share.
        return new(known.Texts, own.FindAll(state => !known.Set.Contains(state)), () => InOrder(lists, known));
    }

    /// <summary>The states of a field that has long and short lists, and where those of the long ones are together, or -1.</summary>
    private static (IReadOnlyList<string> States, int Long) InOrder(List<PdfDictionary> lists, Known known)
    {
        int first = lists.FindIndex(IsLong), last = lists.FindLastIndex(IsLong);
        // With a short list between two long ones, its states come between theirs.
        if (last - first + 1 != known.Of.Count) return (StatesOf(lists).States, -1);
        var (states, own) = StatesOf(lists.GetRange(0, first));
        states.EnsureCapacity(states.Count + known.States.Count + Long);
        int at = states.Exists(known.Set.Contains) ? -1 : states.Count;
        if (at < 0) states.AddRange(known.States.Where(state => !own.Contains(state))); else states.AddRange(known.States);
        foreach (string state in StatesOf(lists.GetRange(last + 1, lists.Count - last - 1)).States) if (!own.Contains(state) && !known.Set.Contains(state)) states.Add(state);
        return (states, at);
    }

    private static bool IsLong(PdfDictionary n) => n.Entries.Count > Long;

    private Known Of(List<PdfDictionary> lists)
    {
        if (_known.TryGetValue(lists[0], out var known) && known.Of.SequenceEqual(lists, ReferenceEqualityComparer.Instance) && Same(known.Names, lists)) return known;
        var (states, set) = StatesOf(lists);
        return _known[lists[0]] = new(lists, lists.SelectMany(n => n.Entries.Keys).ToList(), states.AsReadOnly(), set);
    }

    private static (List<string> States, HashSet<string> Set) StatesOf(List<PdfDictionary> lists)
    {
        var list = new List<string>();
        var met = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in lists)
            foreach (var key in n.Entries.Keys)
                if (PdfFormField.IsState(key) && met.Add(key)) list.Add(key);
        return (list, met);
    }

    private static bool Same(List<string> names, List<PdfDictionary> lists)
    {
        if (lists.Sum(n => (long)n.Entries.Count) != names.Count) return false;
        int i = 0;
        foreach (var n in lists) foreach (var key in n.Entries.Keys) if (!string.Equals(names[i++], key)) return false;
        return true;
    }

    public void Forget() => _known.Clear();
}

/// <summary>
/// The names of the "on" states of a field as a program gets them. The format asks for UTF-8, and a form can have them in
/// the encoding of its other texts instead: such a name is read as those are, where <see cref="NameText"/> keeps its bytes
/// as characters that no program can type or write to a file. A name that would read as another state of the field does
/// is given with those characters, so that each state can be told from the others and set. So is one that would read as "Off".
/// </summary>
/// <param name="shared">The states of the long lists that the field shares with others, made once for all of them, or null.</param>
/// <param name="own">The names of its other states, or of all.</param>
/// <param name="inOrder">All names in the order of the file, and where those of <paramref name="shared"/> are together, or -1.</param>
internal sealed class StateTexts(StateTexts? shared, IReadOnlyList<string> own, Func<(IReadOnlyList<string> Names, int Shared)> inOrder)
{
    private readonly bool _other = own.Any(NameText.HasOtherBytes);
    private Dictionary<string, (string Name, int Place, int Count)>? _reads;
    private HashSet<string>? _names;
    private Dictionary<string, string>? _texts;
    private IReadOnlyList<string>? _inOrder;

    // What the own names read as: the first name that reads so, its place among them, and how many do.
    private Dictionary<string, (string Name, int Place, int Count)> Reads
    {
        get
        {
            if (_reads is not null) return _reads;
            _reads = new(StringComparer.Ordinal);
            for (int i = 0; i < own.Count; i++)
            {
                string text = Read(own[i]);
                _reads[text] = _reads.TryGetValue(text, out var one) ? one with { Count = one.Count + 1 } : (own[i], i, 1);
            }
            return _reads;
        }
    }

    private bool HasOther => _other || shared?._other == true;

    /// <summary>The states as a program gets them, in their order.</summary>
    public IReadOnlyList<string> Texts => _inOrder ??= InOrder();

    private IReadOnlyList<string> InOrder()
    {
        var (names, at) = inOrder();
        // As nearly always: then each name is its own text.
        if (!HasOther) return names;
        if (shared is null) return names.Select(TextOf).ToList().AsReadOnly();
        // Thousands of fields can share thousands of states: those are not read again for each.
        List<string> texts;
        if (at >= 0)
        {
            texts = new(names.Count);
            for (int i = 0; i < at; i++) texts.Add(TextOf(names[i]));
            texts.AddRange(shared.Texts);
            while (texts.Count < names.Count) texts.Add(TextOf(names[texts.Count]));
            foreach (string text in Reads.Keys) if (shared.Reads.TryGetValue(text, out var one)) texts[at + one.Place] = one.Name;
        }
        else
        {
            var known = shared.TextOfEach;
            texts = names.Select(name => known.TryGetValue(name, out string? text) ? text != name && Reads.ContainsKey(text) ? name : text : TextOf(name)).ToList();
        }
        return texts.AsReadOnly();
    }

    private Dictionary<string, string> TextOfEach => _texts ??= own.ToDictionary(name => name, TextOf, StringComparer.Ordinal);

    private static string Read(string name) => NameText.Readable(name) is { Length: > 0 } text and not "Off" ? text : name;

    private bool Has(string name) => (_names ??= new(own, StringComparer.Ordinal)).Contains(name) || shared?.Has(name) == true;

    private int Alike(string text) => (Reads.TryGetValue(text, out var one) ? one.Count : 0) + (shared?.Alike(text) ?? 0);

    /// <summary>What a name says, also one that is no state of the field: that is not given the text of a state, which the field would seem to have then.</summary>
    public string TextOf(string name) => Read(name) is var text && text != name && Alike(text) > (Has(name) ? 1 : 0) ? name : text;

    /// <summary>The state that has a text, by its name in the file, or null.</summary>
    public string? NameOf(string text) => !HasOther || Alike(text) != 1 ? null : Reads.TryGetValue(text, out var one) ? one.Name : shared!.NameOf(text);
}
