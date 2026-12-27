namespace MikuSB.GameServer.Server.CallGS;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public class CallGSApiAttribute(string api) : Attribute
{
    public string Api { get; } = api;
    public bool Settlement { get; init; }
}
