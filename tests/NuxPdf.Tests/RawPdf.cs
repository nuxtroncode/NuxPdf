using System.Security.Cryptography;
using System.Text;

/// <summary>
/// PDF files written out by hand, as another producer would write them, for tests of what NuxPdf reads. NuxPdf
/// has no part in making them, so a test that reads one does not check NuxPdf against itself.
/// </summary>
internal static class RawPdf
{
    /// <summary>
    /// A file with a cross-reference table. The objects are numbered from 1 in the order given, and each is the
    /// text between "obj" and "endobj", one character for each byte.
    /// </summary>
    /// <param name="trailer">The entries of the trailer other than /Size, such as "/Root 1 0 R".</param>
    public static byte[] Build(string trailer, params string[] objects)
    {
        var sb = new StringBuilder("%PDF-1.7\n%âãÏÓ\n");
        var offsets = new List<int>();
        foreach (string body in objects)
        {
            offsets.Add(sb.Length);
            sb.Append(offsets.Count).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        int xref = sb.Length;
        sb.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (int offset in offsets) sb.Append(offset.ToString("D10")).Append(" 00000 n \n");
        sb.Append("trailer\n<</Size ").Append(objects.Length + 1).Append(' ').Append(trailer).Append(">>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        string text = sb.ToString();
        foreach (char c in text)
            if (c > 0xFF) throw new ArgumentException($"U+{(int)c:X4} is not a byte. Give the bytes of a string, not its text.");
        return Encoding.Latin1.GetBytes(text);
    }

    /// <summary>A stream object: its dictionary entries other than /Length, and its data as it is stored.</summary>
    public static string Stream(string entries, byte[] data) =>
        $"<<{entries} /Length {data.Length}>>\nstream\n{Encoding.Latin1.GetString(data)}\nendstream";

    /// <summary>A string written in hexadecimal: &lt;48656C6C6F&gt;.</summary>
    public static string Hex(params byte[] bytes) => "<" + Convert.ToHexString(bytes) + ">";

    /// <summary>A string written between parentheses, with the bytes as they are where the syntax allows it.</summary>
    public static string Literal(params byte[] bytes)
    {
        var sb = new StringBuilder("(");
        foreach (byte b in bytes)
        {
            if (b is (byte)'(' or (byte)')' or (byte)'\\') sb.Append('\\').Append((char)b);
            else if (b is (byte)'\r' or (byte)'\n') sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));   // a reader may change a raw line end
            else sb.Append((char)b);
        }
        return sb.Append(')').ToString();
    }

    // ---- a file protected with a password, by the rules of ISO 32000-1, 7.6 ------------------------------

    /// <summary>The 32 bytes a password is filled up with (ISO 32000-1, 7.6.3.3, algorithm 2, step a).</summary>
    internal static readonly byte[] PasswordPadding =
    {
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    };

    internal static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var result = new byte[data.Length];
        for (int n = 0, i = 0, j = 0; n < data.Length; n++)
        {
            i = (i + 1) & 0xFF;
            j = (j + s[i]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
            result[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
        }
        return result;
    }

    internal static byte[] Padded(string password) => Encoding.Latin1.GetBytes(password).Concat(PasswordPadding).Take(32).ToArray();

    internal static byte[] Xor(byte[] key, int with) => key.Select(b => (byte)(b ^ with)).ToArray();

    /// <summary>
    /// What it takes to write a file protected with RC4 and a 128-bit key: encryption version 4, revision 4, with
    /// a crypt filter of method V2. Such a file may leave its XMP metadata in the clear and say so with
    /// /EncryptMetadata false, which also changes how its key is made.
    /// </summary>
    public sealed class Rc4Protection
    {
        private const int Permissions = -4;   // everything allowed; the two lowest bits are reserved and stay 0
        private readonly byte[] _key;

        /// <summary>The entries to put in the trailer: /ID and /Encrypt.</summary>
        public string TrailerEntries { get; }

        public Rc4Protection(string userPassword, string ownerPassword, bool encryptMetadata)
        {
            var id = Encoding.ASCII.GetBytes("0123456789abcdef");

            // Algorithm 3: the /O entry, which is the user password encrypted with a key made from the owner password.
            var ownerKey = MD5.HashData(Padded(ownerPassword));
            for (int i = 0; i < 50; i++) ownerKey = MD5.HashData(ownerKey);
            var o = Padded(userPassword);
            for (int i = 0; i < 20; i++) o = Rc4(Xor(ownerKey, i), o);

            // Algorithm 2: the key of the file. Revision 4 adds four bytes of 0xFF when the metadata is not encrypted.
            var input = Padded(userPassword).Concat(o).Concat(BitConverter.GetBytes(Permissions)).Concat(id);
            if (!encryptMetadata) input = input.Concat(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            _key = MD5.HashData(input.ToArray());
            for (int i = 0; i < 50; i++) _key = MD5.HashData(_key);

            // Algorithm 5: the /U entry, from which a reader tells that the user password is right.
            var u = MD5.HashData(PasswordPadding.Concat(id).ToArray());
            for (int i = 0; i < 20; i++) u = Rc4(Xor(_key, i), u);
            u = u.Concat(new byte[16]).ToArray();

            TrailerEntries = $"/ID [{Hex(id)} {Hex(id)}] /Encrypt <</Filter /Standard /V 4 /R 4 /Length 128 " +
                "/CF <</StdCF <</CFM /V2 /AuthEvent /DocOpen /Length 16>>>> /StmF /StdCF /StrF /StdCF " +
                $"/O {Hex(o)} /U {Hex(u)} /P {Permissions}{(encryptMetadata ? "" : " /EncryptMetadata false")}>>";
        }

        /// <summary>Algorithm 1: the bytes of a string or a stream of the object with this number, encrypted.</summary>
        public byte[] Encrypt(int objectNumber, byte[] data)
        {
            var seed = _key.Concat(new byte[] { (byte)objectNumber, (byte)(objectNumber >> 8), (byte)(objectNumber >> 16), 0, 0 }).ToArray();
            return Rc4(MD5.HashData(seed), data);
        }
    }
}
