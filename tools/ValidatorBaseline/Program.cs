using NuxPdf.Tools.ValidatorBaseline;

// Compares veraPDF reports with the checked-in baseline. See CONTRIBUTING.md, "Validators in CI".
//
//   ValidatorBaseline --baseline <file.json> [--samples <folder>] [--proposed <file.json>] [--summary <file.md>] <report.xml>...
//
// Exit code 0: nothing got worse. 1: something got worse. 2: bad arguments or unreadable input.

return Cli.Run(args, Console.Out, Console.Error);
