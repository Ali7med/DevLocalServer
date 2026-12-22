using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The certificate authority that lets this computer's browsers trust local sites (CR-55).</summary>
/// <remarks>
/// It belongs to one user, and exists only after they turned it on. Its key cannot be copied off
/// this computer, and its certificate says it may vouch for local names and nothing else.
/// </remarks>
public interface ILocalHttps
{
    /// <summary>Whether local sites can be served over HTTPS without a browser warning.</summary>
    bool IsOn { get; }

    /// <summary>
    /// Creates the authority and asks Windows to trust it. Windows asks the user in its own
    /// words, and a refusal is a cancellation that leaves nothing behind.
    /// </summary>
    Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Destroys the authority's key and removes the trust, about which Windows asks again.
    /// Without <paramref name="mayAsk"/> only the key goes, which leaves a trusted certificate
    /// that nothing can ever sign with.
    /// </summary>
    Task<OperationResult> TurnOffAsync(bool mayAsk = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the two files hold a certificate for exactly these names, still valid for a while.
    /// The value says whether they were written.
    /// </summary>
    Task<OperationResult<bool>> CertifyAsync(
        string certificateFile,
        string keyFile,
        IReadOnlyCollection<string> hosts,
        CancellationToken cancellationToken = default);
}
