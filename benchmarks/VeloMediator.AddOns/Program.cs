using VeloMediator.AddOns;

// Compares each add-on package with code that does the same by hand. run-addons.sh starts it in several processes.
switch (args)
{
    case ["behaviors"]:
        await BehaviorCosts.Run();
        break;
    case ["http"]:
        await HttpCosts.Run();
        break;
    case ["database", var server, var connection]:
        await DatabaseCosts.Run(server, connection);
        break;
    default:
        Console.Error.WriteLine("behaviors | http | database (postgresql|sqlserver) <connection string without a database>");
        return 2;
}

return 0;
