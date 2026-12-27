using NuxPdf.Tools.TestParts;

// Runs one part of the tests, as a job of .github/workflows/ci.yml does. docs/working-agreement.md, "CI", says why
// the tests are divided. Run it from the root of the repository after a Release build:
//
//   dotnet run --project tools/TestParts -c Release --no-build -- run <part>     (Parts.cs has the parts)
//   dotnet run --project tools/TestParts -c Release --no-build -- check          every test is in exactly one part
//
// Both take the tests of the build for .NET 10, or, with net11.0 as one more argument, those of the build for .NET 11.
//
// Exit code 0: the tests of the part ran, and none failed but those that were too slow, where that is a warning.
// 1: a test failed, or the part did not run as it should. 2: bad arguments.

return Cli.Run(args, Console.Out);
