using System.Globalization;
using System.Text;

namespace NuxPdf;

/// <summary>
/// Makes the text of a payment code for an invoice, and the reference that goes with it. Every value is checked first, and an
/// <see cref="ArgumentException"/> says what is wrong. Whether the account exists, and whose it is, only a bank knows.
/// </summary>
public static class PaymentCode
{
    /// <summary>
    /// The text of a code for a bank transfer in euro (SEPA), by the guideline EPC069-12 of the European Payments Council. Give it to
    /// <see cref="Layout.BlockContainer.AddQrCode(string, double?, string?, QrErrorCorrection, bool)"/> or
    /// <see cref="PdfGraphics.DrawQrCode(string, double, double, double, QrErrorCorrection, bool)"/> without another error correction.
    /// </summary>
    /// <param name="name">Who gets the money, 70 characters at most.</param>
    /// <param name="iban">The account, with or without spaces.</param>
    /// <param name="amount">The amount in euro, or null to let the payer fill it in.</param>
    /// <param name="message">What the transfer is for, such as the number of the invoice, 140 characters at most.</param>
    /// <param name="reference">A creditor reference that starts with RF, in place of the message: see <see cref="CreditorReference"/>.</param>
    /// <param name="bic">The BIC of the bank, which is needed only outside the European Economic Area.</param>
    /// <returns>The text for the code. It is not for people: write the name, the IBAN, the amount and the message beside the code too.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="iban"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is not from 0.01 to 999,999,999.99.</exception>
    /// <exception cref="ArgumentException">
    /// The length or the check digits of the IBAN are wrong, its country is not in SEPA, or it is a QR-IBAN; the check digits of the reference are wrong; the amount has more than
    /// two decimals; there is a message and a reference; or a text is empty, too long, or has a line break or an invisible character.
    /// </exception>
    public static string Sepa(string name, string iban, decimal? amount, string? message = null, string? reference = null, string? bic = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        name = PaymentRules.Line(name, "The name", 70, nameof(name), required: true)!;
        iban = PaymentRules.Iban(iban, nameof(iban));
        if (PaymentRules.SepaLength(iban) == 0)
            throw new ArgumentException($"The IBAN \"{iban}\" starts with {iban[..2]}, and that is no country of SEPA, so no bank could make the transfer that the code asks for. Give an account in a SEPA country, or make no code and write the details of the bank on the invoice.", nameof(iban));
        if (PaymentRules.IsQrIban(iban))
            throw new ArgumentException($"\"{iban}\" is a QR-IBAN, which takes payments in Swiss francs alone, and a SEPA code is for euro. Give the ordinary IBAN of the account.", nameof(iban));
        if (amount is { } euro) PaymentRules.Amount(euro, nameof(amount));
        message = PaymentRules.Line(message, "The message", 140, nameof(message));
        if (reference != null) reference = PaymentRules.Creditor(reference, nameof(reference));
        if (message != null && reference != null) throw new ArgumentException("A SEPA code holds a message or a reference, not both. Leave one of them out.", nameof(message));
        if (bic != null) bic = PaymentRules.Solid(bic, "The BIC", nameof(bic)).ToUpperInvariant();
        if (bic != null && !(bic.Length is 8 or 11 && bic.All(char.IsAsciiLetterOrDigit) && bic.AsSpan(0, 6).IndexOfAnyExceptInRange('A', 'Z') < 0))
            throw new ArgumentException($"\"{PaymentRules.Shown(bic)}\" is no BIC, which has 8 or 11 letters and digits. Leave it out inside the European Economic Area.", nameof(bic));
        string text = string.Join('\n', "BCD", "002", "1", "SCT", bic, name, iban, amount is { } value ? "EUR" + PaymentRules.Written(value) : "", "", reference, message).TrimEnd('\n');
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > 331) throw new ArgumentException($"The SEPA code would hold {bytes} bytes, and the guideline allows 331. Letters such as ü take two bytes: shorten the message or the name.", message is null ? nameof(name) : nameof(message));
        return text;
    }

    /// <summary>A creditor reference (ISO 11649): RF, two check digits, and the number.</summary>
    /// <param name="number">Up to 21 letters A to Z and digits of your own, such as the number of the invoice. Spaces are left out.</param>
    /// <exception cref="ArgumentNullException"><paramref name="number"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="number"/> is empty, too long, or has another sign in it, such as a hyphen.</exception>
    public static string CreditorReference(string number)
    {
        number = PaymentRules.Solid(number, "The number", nameof(number)).ToUpperInvariant();
        if (number.Length is 0 or > 21 || !number.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException($"\"{PaymentRules.Shown(number)}\" cannot become a creditor reference: give 1 to 21 letters A to Z and digits, without other signs.", nameof(number));
        return "RF" + (98 - PaymentRules.Mod97(number + "RF00")).ToString("00", CultureInfo.InvariantCulture) + number;
    }
}

/// <summary>The checks of what a payment code holds. Each throws with a message that says what to write instead.</summary>
internal static class PaymentRules
{
    public static string Shown(string text) => text.Length > 60 ? text[..60] + "..." : text;
    public static string Written(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
    public static string Solid(string text, string what, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);
        AllSeen(text, what, parameter);
        return string.Concat(text.Where(c => c is not (' ' or '\u00A0' or '\u202F')));
    }

    /// <summary>The rest of a division by 97, letters counting as 10 to 35 (ISO 7064).</summary>
    public static int Mod97(string text)
    {
        int rest = 0;
        foreach (char c in text)
        {
            int value = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            rest = (rest * (value > 9 ? 100 : 10) + value) % 97;
        }
        return rest;
    }

    /// <summary>
    /// How long the IBANs of the SEPA countries are. The countries: European Payments Council, "Overview SEPA Scheme Participants" (EPC171-26, 12 June 2026).
    /// That list alone decides: the registry below does not mark AL, MD, ME, MK and RS as countries of SEPA. Jersey, Guernsey and the Isle of Man have GB, the French
    /// overseas departments FR and Åland FI. The lengths: IBAN Registry of SWIFT, the registration authority for ISO 13616, with entries up to September 2026. All 42
    /// were compared with it on 30 December 2026.
    /// </summary>
    private const string SepaLengths =
        "AD24 AL28 AT20 BE16 BG22 CH21 CY28 CZ24 DE22 DK18 EE20 ES24 FI18 FR27 GB22 GI23 GR27 HR21 HU28 IE22 IS26 IT27 " +
        "LI21 LT20 LU20 LV21 MC27 MD24 ME22 MK19 MT31 NL18 NO15 PL28 PT25 RO24 RS22 SE24 SI19 SK24 SM27 VA22";

    /// <summary>How many characters an IBAN of this country has; 0 where the country is not in SEPA.</summary>
    public static int SepaLength(string iban)
    {
        for (int i = 0; i < SepaLengths.Length; i += 5)
            if (iban.AsSpan(0, 2).SequenceEqual(SepaLengths.AsSpan(i, 2))) return int.Parse(SepaLengths.AsSpan(i + 2, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        return 0;
    }

    /// <summary>
    /// Whether the check digits after the first two letters are right. They are 98 less a rest from 0 to 96, so 00, 01 and 99 are always wrong, also where the rest of
    /// the division is that of the right ones, 97 more or less.
    /// </summary>
    private static bool Checks(string text) => Mod97(text[4..] + text[..4]) == 1 && text[2..4] is not ("00" or "01" or "99");

    public static string Iban(string iban, string parameter)
    {
        iban = Solid(iban, "The IBAN", parameter).ToUpperInvariant();
        if (iban.Length is < 15 or > 34 || !iban.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiLetter(iban[0]) || !char.IsAsciiLetter(iban[1]) || !char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3]))
            throw new ArgumentException($"\"{Shown(iban)}\" is no IBAN: that is two letters, two check digits and the account, 15 to 34 letters and digits together.", parameter);
        if (SepaLength(iban) is > 0 and var length && iban.Length != length)
            throw new ArgumentException($"The IBAN \"{iban}\" has {iban.Length} letters and digits, and one that starts with {iban[..2]} has {length}. Copy it again from the bank.", parameter);
        if (!Checks(iban))
            throw new ArgumentException($"The check digits of the IBAN \"{iban}\" do not match the rest, so a letter or a digit in it is wrong. Copy it again from the bank.", parameter);
        return iban;
    }

    /// <summary>Whether an IBAN that was checked is a QR-IBAN of Switzerland or Liechtenstein: the number of its bank is from 30000 to 31999.</summary>
    public static bool IsQrIban(string iban) => iban[..2] is "CH" or "LI" && int.TryParse(iban.AsSpan(4, 5), NumberStyles.None, CultureInfo.InvariantCulture, out int bank) && bank is >= 30000 and <= 31999;

    public static string Creditor(string reference, string parameter)
    {
        reference = Solid(reference, "The reference", parameter).ToUpperInvariant();
        if (reference.Length is < 5 or > 25 || !reference.StartsWith("RF", StringComparison.Ordinal) || !reference.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException($"\"{Shown(reference)}\" is no creditor reference, which starts with RF and has 5 to 25 letters and digits. PaymentCode.{nameof(PaymentCode.CreditorReference)}(\"your number\") makes one.", parameter);
        if (!Checks(reference))
            throw new ArgumentException($"The check digits of the reference \"{reference}\" do not match the rest. PaymentCode.{nameof(PaymentCode.CreditorReference)}(\"{reference[4..]}\") makes it with the right ones.", parameter);
        return reference;
    }

    public static void Amount(decimal amount, string parameter)
    {
        if (amount is < 0.01m or > 999999999.99m) throw new ArgumentOutOfRangeException(parameter, amount, "A payment code holds an amount from 0.01 to 999,999,999.99. Give null to let the payer fill it in, and make no code for a credit note.");
        if (decimal.Round(amount, 2) != amount) throw new ArgumentException($"The amount {amount.ToString(CultureInfo.InvariantCulture)} has more than two decimals. Round it as the total on the invoice is rounded: decimal.Round(total, 2, MidpointRounding.AwayFromZero).", parameter);
    }

    /// <summary>
    /// Refuses what nobody sees, and a program that compares the name with that of the account does: such characters come along when a text is copied from
    /// a web page or a mail. Letters, their accents, signs and every kind of space are taken.
    /// </summary>
    private static void AllSeen(string text, string what, string parameter)
    {
        int at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            // A half of a pair of surrogates is given as this sign too, which is what another program put for a character that it could not read.
            if (rune.Value == 0xFFFD) throw new ArgumentException($"{what} has a damaged character at index {at}: half of one, or the sign \uFFFD for one that was lost. Was the text cut there, or read with the wrong encoding?", parameter);
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.PrivateUse
                || rune.Value is 0x034F or 0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0 or (>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF))
                throw new ArgumentException($"{what} has an invisible character (U+{rune.Value:X4}) at index {at}, which often comes along when a text is copied. Leave it out.", parameter);
            at += rune.Utf16SequenceLength;
        }
    }

    /// <summary>One line of text without control characters and others that are not seen, trimmed; null for nothing.</summary>
    public static string? Line(string? text, string what, int most, string parameter, bool required = false)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return required ? throw new ArgumentException($"{what} is empty, and the payment code needs it.", parameter) : null;
        if (text.EnumerateRunes().Count() is var length && length > most) throw new ArgumentException($"{what} \"{Shown(text)}\" has {length} characters, and a payment code has room for {most}.", parameter);
        AllSeen(text, what, parameter);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsControl(rune) || rune.Value is 0x2028 or 0x2029) throw new ArgumentException($"{what} \"{Shown(text.ReplaceLineEndings(" "))}\" has a line break, a tab or another control character. Write it on one line.", parameter);
        }
        return text;
    }
}
