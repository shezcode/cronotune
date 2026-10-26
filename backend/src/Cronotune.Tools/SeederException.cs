namespace Cronotune.Tools;

// A failure the person running the seeder can act on: the command prints its message and exits with 1.
public sealed class SeederException(string message) : Exception(message);
