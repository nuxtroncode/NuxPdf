using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfForm
{
    // The groups that fields are in, by their full names: "address" for "address.city". The first of each name.
    private readonly Dictionary<string, PdfRef> _groups = new(StringComparer.Ordinal);
    // Whether a program was given the list of the fields as it is now: it may be going through it.
    private bool _listGiven;

    /// <summary>The group of the name that the form has, or null: one of which all fields went with removed pages goes with them.</summary>
    private PdfRef? GroupOf(string name)
    {
        Follow();
        return _groups.TryGetValue(name, out var group) && !Went((PdfDictionary)group.Value) ? group : null;
    }

    /// <summary>
    /// Why a new field cannot have a name that no field has: it is that of a group, or a part of it is that of a field. Null where it can.
    /// </summary>
    internal string? WhyNoNew(string name)
    {
        if (GroupOf(name) is not null) return $"\"{Cut(name)}\" is the name of a group already, as another field is named \"{Cut(name)}.\" and more";
        for (int dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
            if (FindField(name[..dot]) is not null) return $"\"{Cut(name[..dot])}\" is the name of a field already, so it cannot be that of a group with \"{Cut(name)}\" in it";
        return null;
    }

    /// <summary>
    /// Puts a new field at the end of the form, or of the group that its name says, which is made where there is none. Nothing is read
    /// anew for it: with a form that is read again for each, making many fields one by one would cost the square of their number.
    /// </summary>
    internal PdfFormField Add(PdfRef field, string name)
    {
        FreshNames();
        _doc.FieldTreeChanges++;
        var dict = (PdfDictionary)field.Value;
        PutInto(dict, field, name);
        var entry = new PdfFormField(this, dict, name) { Place = _entries.Count };
        _entries.Add(entry);
        _named[name] = entry;
        _dictionaries?.Add(dict);
        if (_listGiven) (_fields, _listGiven) = (new(_fields), false);
        _fields.Add(entry);
        _fieldsShown = _fields.AsReadOnly();
        return entry;
    }

    private void PutInto(PdfDictionary what, PdfRef reference, string name)
    {
        int dot = name.LastIndexOf('.');
        what.SetText("T", name[(dot + 1)..]);
        PdfDictionary list = _acro;
        if (dot >= 0)
        {
            string above = name[..dot];
            if (GroupOf(above) is not { } group)
            {
                _groups[above] = group = new PdfRef(new PdfDictionary { ["Kids"] = new PdfArray() });
                PutInto((PdfDictionary)group.Value, group, above);
            }
            what["Parent"] = group;
            list = (PdfDictionary)group.Value;
        }
        string key = dot >= 0 ? "Kids" : "Fields";
        if (list.GetArray(key) is not { } items) list[key] = items = new PdfArray();
        items.Add(reference);
    }
}
