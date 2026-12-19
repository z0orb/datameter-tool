namespace DataMeter.Capture.Etw;

public static class EtwProviderGuids
{
    public static readonly Guid KernelNetwork = new("7dd42a49-5329-4832-8dfd-43d979153a88");
    public static readonly Guid KernelProcess = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");
    public static readonly Guid DnsClient = new("1c95126e-7eea-49a9-a3fe-a378b03ddb4d");

    // WINEVENT_KEYWORD_PROCESS for Microsoft-Windows-Kernel-Process
    public const ulong KernelProcessKeyword = 0x10;
}
