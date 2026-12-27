using System.Reflection;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[CallGSApi("House_Request")]
public class House_Request : ICallGSHandler
{
    private static readonly Dictionary<string, IHouseFuncHandler> Handlers = [];

    static House_Request()
    {
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
        {
            foreach (var attr in type.GetCustomAttributes<HouseFuncAttribute>())
                Handlers.Add(attr.FuncName, (IHouseFuncHandler)Activator.CreateInstance(type)!);
        }
    }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var name = ScriptRequest.Text(ScriptRequest.Parse(param)?["FuncName"]);
        if (name != null && Handlers.TryGetValue(name, out var handler))
        {
            await handler.Handle(connection, param);
            return;
        }

        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply("CompleteAchievementRsp", false));
    }
}
