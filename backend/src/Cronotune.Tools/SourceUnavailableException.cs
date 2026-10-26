namespace Cronotune.Tools;

// One lookup a year source kept refusing; the track is left without that date for the next run of years to retry.
public sealed class SourceUnavailableException(string message) : Exception(message);
