namespace Soenneker.Utils.Retry;

/// <summary>Randomization applied to a computed retry delay.</summary>
public enum Jitter
{
    /// <summary>Use the entire delay.</summary>
    None,
    /// <summary>Choose a delay between zero and the entire delay.</summary>
    Full,
    /// <summary>Choose a delay between half and the entire delay.</summary>
    Equal
}
