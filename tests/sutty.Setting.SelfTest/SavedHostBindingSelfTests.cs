using sutty.UI.Services;

internal static class SavedHostBindingSelfTests
{
    public static void Run()
    {
        Assert(SavedHostBinding.Create(null, "c", "a.example", 22, "root") is null &&
               SavedHostBinding.Create(" ", null, "a.example", 22, "root") is null, "a form without a saved host has no binding");

        // Loaded into the form, before any connection.
        var saved = SavedHostBinding.Create("id", "credential", " a.example ", 22, "root")!;
        Assert(!saved.IsAnotherServer("A.example", 22, "root", ""), "the same server stays the same host");
        Assert(saved.IsAnotherServer("b.example", 22, "root", "") && saved.IsAnotherServer("a.example", 2222, "root", "") &&
               saved.IsAnotherServer("a.example", 22, "deploy", ""), "another address, port or user is another host");
        Assert(!saved.IsAnotherServer("a.example", 22, "root", "SshJump|bastion|22|"),
            "a loaded host keeps its identity while its route is edited");

        // After a connection from a form the user typed.
        var typed = saved with { TypedRoute = "SshJump|bastion-a|22|" };
        Assert(!typed.IsAnotherServer("a.example", 22, "root", "SshJump|BASTION-A|22|"), "the same route is the same host");
        Assert(typed.IsAnotherServer("a.example", 22, "root", "SshJump|bastion-b|22|") &&
               typed.IsAnotherServer("a.example", 22, "root", "Direct||0|"),
            "the same address behind another jump host must not replace the saved host");

        Assert(saved.IsAnotherServer("a.example", 22, "root", "", telnet: true) &&
               !(saved with { IsTelnet = true, Username = "" }).IsAnotherServer("a.example", 22, "", "", telnet: true),
            "SSH and Telnet at one address are two hosts");

        // Imported hosts can lack a username. Completing them is an edit, moving them is not.
        var imported = SavedHostBinding.Create("id", null, "a.example", 22, "")!;
        Assert(!imported.IsAnotherServer("a.example", 22, "root", "") && imported.IsAnotherServer("b.example", 22, "root", ""),
            "only a missing username may be filled in");
        Console.WriteLine("Saved host form binding self-tests passed.");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Saved host binding self-test failed: {name}.");
    }
}
