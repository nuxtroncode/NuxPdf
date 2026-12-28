/// <summary>
/// Checks signatures with programs that share no code with NuxPdf or with Microsoft's package: Apache PDFBox finds them and
/// the bytes they are for, and Bouncy Castle, which is inside PDFBox's app jar, checks them.
/// </summary>
internal static class SignatureReader
{
    /// <summary>For each file the signatures in the order they were made: "valid" or "wrong", and "whole" or "part" of the file. Skips the calling test when there is no PDFBox.</summary>
    public static string[] Read(params (byte[] File, string Password)[] files)
    {
        string? pdfBox = Environment.GetEnvironmentVariable(IndependentReader.JarVariable);
        if (string.IsNullOrEmpty(pdfBox)) return CodeReader.Missing<string[]>($"Checking signatures needs Apache PDFBox: set {IndependentReader.JarVariable} to the path of the pdfbox-app jar.");
        return CodeReader.InFolder(folder =>
        {
            var arguments = new List<string> { "-Xms16m", "-XX:+UseSerialGC", "-Djava.awt.headless=true", "-cp", pdfBox, Path.Combine(AppContext.BaseDirectory, "readers", "CheckSignatures.java") };
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.Combine(folder, $"{i}.pdf");
                File.WriteAllBytes(name, files[i].File);
                arguments.AddRange([name, files[i].Password]);
            }
            var (exitCode, printed, errors) = CodeReader.Run(IndependentReader.Java(), arguments);
            if (exitCode != 0) throw new InvalidOperationException($"CheckSignatures.java ended with code {exitCode}. It printed: {errors}{printed}");
            return printed.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        });
    }
}
