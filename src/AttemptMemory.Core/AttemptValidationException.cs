namespace AttemptMemory.Core;

/// <summary>Raised when input is rejected. The message is safe to show to the agent.</summary>
public sealed class AttemptValidationException(string message) : Exception(message);
