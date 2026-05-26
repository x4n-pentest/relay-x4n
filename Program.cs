using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

class Program
{
    static async Task Main(string[] args)
    {
        string? listenAddr = null;
        string? remoteAddr = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-l" && i + 1 < args.Length)
                listenAddr = args[++i];
            else if (args[i] == "-r" && i + 1 < args.Length)
                remoteAddr = args[++i];
        }

        if (listenAddr == null || remoteAddr == null)
        {
            Console.Error.WriteLine("Usage: relay-x4n.exe -l 0.0.0.0:1234 -r 192.168.1.1:4444");
            Environment.Exit(1);
        }

        var (listenHost, listenPort) = ParseAddr(listenAddr);
        var (remoteHost, remotePort) = ParseAddr(remoteAddr);

        SilentFirewallAllow("relay-x4n", listenPort);

        var listener = new TcpListener(IPAddress.Parse(listenHost), listenPort);
        listener.Start();
        Console.Error.WriteLine($"[*] relay-x4n listening on {listenAddr} -> forwarding to {remoteAddr}");

        while (true)
        {
            var client = await listener.AcceptTcpClientAsync();
            var ep = (IPEndPoint)client.Client.RemoteEndPoint!;
            Console.Error.WriteLine($"[+] Inbound from {ep.Address}:{ep.Port}");
            _ = HandleClient(client, remoteHost, remotePort);
        }
    }

    static async Task HandleClient(TcpClient inbound, string remoteHost, int remotePort)
    {
        TcpClient outbound = new TcpClient();
        try
        {
            await outbound.ConnectAsync(remoteHost, remotePort);
            Console.Error.WriteLine($"[*] Forwarding to {remoteHost}:{remotePort}");

            var inStream  = inbound.GetStream();
            var outStream = outbound.GetStream();

            var t1 = PipeAsync(inStream, outStream);
            var t2 = PipeAsync(outStream, inStream);

            await Task.WhenAny(t1, t2);
            Console.Error.WriteLine("[*] Session ended");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[-] {ex.Message}");
        }
        finally
        {
            inbound.Close();
            outbound.Close();
        }
    }

    static async Task PipeAsync(NetworkStream src, NetworkStream dst)
    {
        var buf = new byte[65536];
        int n;
        try
        {
            while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
            {
                await dst.WriteAsync(buf, 0, n);
                await dst.FlushAsync();
            }
        }
        catch { }
    }

    static (string host, int port) ParseAddr(string addr)
    {
        int idx = addr.LastIndexOf(':');
        return (addr[..idx], int.Parse(addr[(idx + 1)..]));
    }

    // Adds an inbound allow rule via netsh so Windows does not pop up the firewall dialog.
    // Requires admin rights; silently skipped if not elevated.
    static void SilentFirewallAllow(string ruleName, int port)
    {
        try
        {
            string exe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            string args = $"advfirewall firewall add rule " +
                          $"name=\"{ruleName}\" dir=in action=allow protocol=TCP " +
                          $"localport={port} program=\"{exe}\" enable=yes";
            var psi = new ProcessStartInfo("netsh", args)
            {
                UseShellExecute  = false,
                CreateNoWindow   = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true
            };
            Process.Start(psi)?.WaitForExit(3000);
        }
        catch { }
    }
}
