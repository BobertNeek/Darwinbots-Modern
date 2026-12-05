namespace Darwinbots.Desktop.Core;

// A load rejected by native decoding before the running world could be replaced.
public sealed class RecoveryArtifactRejectedException(string message) : InvalidOperationException(message);
