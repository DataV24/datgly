namespace Vectors;

/// <summary>An AES-256-GCM test vector, everything in lowercase hex.</summary>
public sealed record Vector(string Key, string Nonce, string Aad, string Plaintext, string Ciphertext, string Tag);
