// Writes the documentation file a package ships: what the compiler wrote, without the descriptions of
// what a program that uses the package cannot reach. The compiler describes every member that has a
// comment, internal and private ones too, and has no setting for it. An editor shows none of those,
// but a person or an AI assistant that reads the file would take them for something to use.
//   PublicDescriptions <assembly> <documentation file of the compiler> <file to write> [<assembly it needs>...]
// The build of src/NuxPdf runs it after the compiler (NuxPdf.csproj), so that the file beside the
// assembly, the one the tests read and the one in the package are the same. It stops the build when
// something public has no description, and when a description of something public refers to something
// that is not: that reference would lead nowhere.
// The file has the same bytes whichever system it is built on: UTF-8 without a mark, and \n.

using System.Text;
using System.Xml;
using System.Xml.Linq;
using NuxPdf.Tools;

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: PublicDescriptions <assembly> <documentation file of the compiler> <file to write> [<assembly it needs>...]");
    return 2;
}

var members = PublicMembers.Of(File.ReadAllBytes(args[0]), [.. args[3..].Select(File.ReadAllBytes)]);
// Reading XML makes every line end a \n, whatever the source files and the compiler had.
var document = XDocument.Load(args[1], LoadOptions.PreserveWhitespace);
foreach (var member in document.Descendants("member").Where(member => !members.Names.Contains((string?)member.Attribute("name") ?? "")).ToList())
{
    // The line break and the indentation before it go with it.
    if (member.PreviousNode is XText space && string.IsNullOrWhiteSpace(space.Value)) space.Remove();
    member.Remove();
}

if (members.WrongWith(document, Path.GetFileNameWithoutExtension(args[0]) + ".") is { } wrong)
{
    // In the form the build shows as an error of its own.
    Console.Error.WriteLine($"{args[1]} : error PUBLICXML: the documentation file of the package {wrong}");
    return 1;
}

using (var writer = XmlWriter.Create(args[2], new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineChars = "\n", NewLineHandling = NewLineHandling.None }))
{
    document.Save(writer);
}
return 0;
