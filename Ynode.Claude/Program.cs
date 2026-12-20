namespace Ynode.Claude;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        // UCI mode: a chess GUI started us (stdin is a pipe, not the keyboard).
        // No window is opened and nothing else is printed before the GUI's first command.
        if (Console.IsInputRedirected)
        {
            Uci.Run();
            return;
        }

        Console.WriteLine("Ynode.Claude started");

        var pos = new Pos();
        pos.Print();

        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }    
}