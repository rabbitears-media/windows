namespace RabbitEars.Core;

/// <summary>Which of the server's clients this app is, as the spec's `device` security scheme names it.</summary>
public enum ClientName
{
    Windows,
    Xbox,
}

/// <summary>What every request says of the app that sends it.</summary>
public sealed record ClientInfo(ClientName Name, string AppVersion, string DeviceModel)
{
    /// <summary>The server release this build is written against: openapi.yaml's info.version.</summary>
    public const string ApiVersion = "0.65.0";

    /// <summary>
    /// The oldest server this build works with, the oldest whose recorded answers the contract
    /// tests read. The only version comparison the app makes.
    /// </summary>
    public const string FloorVersion = "0.60.0";

    public string WireName => Name == ClientName.Xbox ? "xbox" : "windows";
}
