namespace DevServer.Core.Abstractions;

/// <summary>The authorities Windows trusts for the current user (CR-55).</summary>
/// <remarks>Both changes may wait for the user, whom Windows asks. False means they refused.</remarks>
public interface ICertificateTrust
{
    bool IsTrusted(byte[] certificate);

    bool Trust(byte[] certificate);

    bool Distrust(byte[] certificate);
}
