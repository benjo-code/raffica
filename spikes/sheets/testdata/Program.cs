using System.Text;

namespace SheetsTestData;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            switch (args.FirstOrDefault())
            {
                case "verify" when args.Length == 2:
                    {
                        var error = Verifier.Verify(args[1]);
                        if (error is null) { Console.WriteLine("verify: ok"); return 0; }
                        Console.Error.WriteLine("verify: " + error);
                        return 1;
                    }
                case "generate" when args.Length == 3 && args[1] == "--out":
                    Generator.Generate(args[2]);
                    Console.WriteLine("generate: wrote " + args[2]);
                    return 0;
                default:
                    Console.Error.WriteLine("usage: sheets-testdata generate --out <dir> | verify <dir>");
                    return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 2;
        }
    }
}
