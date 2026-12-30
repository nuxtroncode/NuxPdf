// Takes the signature that nuget.org adds out of a package, which gives back the file that was sent to nuget.org,
// byte for byte: the file on the GitHub release of that version. Needs the .NET 10 SDK and nothing else.
//
//     dotnet run RemoveNuGetSignature.cs -- NuxPdf.1.0.0.nupkg NuxPdf.1.0.0.unsigned.nupkg
//
// It writes the second file and prints its SHA-256. It does not check the signature: "dotnet nuget verify" does.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

if (args.Length != 2) return Fail("usage: dotnet run RemoveNuGetSignature.cs -- <signed package> <file to write>");
var signed = File.ReadAllBytes(args[0]);

// A zip file: the entries one after the other, then the list of them (the central directory), then the end record.
var end = signed.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
if (end < 0 || end + 22 > signed.Length) return Fail($"{args[0]} is not a zip file");
int count = Read16(end + 10), size = Read32(end + 12), start = Read32(end + 16);
if (count is 0 or 0xFFFF || start < 0 || size < 0 || (long)start + size > end) return Fail($"{args[0]} is a zip file of a kind that this does not read");

var records = new List<(string Name, int Local, int At, int Length)>();
for (var (at, i) = (start, 0); i < count; i++)
{
    if (at + 46 > end || !signed.AsSpan(at, 4).SequenceEqual("PK\u0001\u0002"u8)) return Fail($"the list of files in {args[0]} is damaged");
    var length = 46 + Read16(at + 28) + Read16(at + 30) + Read16(at + 32);
    records.Add((Encoding.UTF8.GetString(signed, at + 46, Read16(at + 28)), Read32(at + 42), at, length));
    at += length;
}

var signature = records.FindIndex(record => record.Name == ".signature.p7s");
if (signature < 0) return Fail($"{args[0]} has no signature: there is no .signature.p7s in it");
// NuGet puts it last, both times. Anything else is not what nuget.org serves, and is not taken apart here.
if (signature != records.Count - 1 || records.Any(record => record.Local > records[signature].Local))
    return Fail($"the signature is not the last entry of {args[0]}, as NuGet writes it");

var cut = records[signature].Local;
var listed = records[signature].At - start;
var unsigned = new byte[cut + listed + signed.Length - end];
signed.AsSpan(0, cut).CopyTo(unsigned);
signed.AsSpan(start, listed).CopyTo(unsigned.AsSpan(cut));
signed.AsSpan(end).CopyTo(unsigned.AsSpan(cut + listed));
var record = unsigned.AsSpan(cut + listed);
BinaryPrimitives.WriteUInt16LittleEndian(record[8..], (ushort)(count - 1));
BinaryPrimitives.WriteUInt16LittleEndian(record[10..], (ushort)(count - 1));
BinaryPrimitives.WriteInt32LittleEndian(record[12..], listed);
BinaryPrimitives.WriteInt32LittleEndian(record[16..], cut);

File.WriteAllBytes(args[1], unsigned);
Console.WriteLine($"{Convert.ToHexStringLower(SHA256.HashData(unsigned))}  {args[1]}");
return 0;

int Read16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(signed.AsSpan(at));
int Read32(int at) => BinaryPrimitives.ReadInt32LittleEndian(signed.AsSpan(at));

static int Fail(string message)
{
    Console.Error.WriteLine($"FAIL: {message}");
    return 1;
}
