using System.IO;
using KeyboardStudio.Tests;

// Point the app's data folder at a fresh temporary folder before anything reads it: the tests never touch real settings.
var home = Path.Combine(Path.GetTempPath(), $"kbstudio-tests-{Guid.NewGuid():N}");
Directory.CreateDirectory(home);
Environment.SetEnvironmentVariable("KEYBOARDSTUDIO_HOME", home);

int failed = 0, passed = 0;
foreach (var (group, tests) in new[] { ("Protocol", ProtocolTests.All()), ("App", AppTests.All()), ("Layers", LayerTests.All()), ("Profiles", ProfileTests.All()) })
{
    Console.WriteLine($"\n{group}");
    foreach (var (name, run) in tests)
    {
        try
        {
            run();
            passed++;
            Console.WriteLine($"  PASS  {name}");
        }
        catch (Exception e)
        {
            failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"  FAIL  {name}\n      {(e is CheckFailed ? e.Message : e.ToString())}");
            Console.ResetColor();
        }
    }
}
try { Directory.Delete(home, recursive: true); } catch (IOException) { }
Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
