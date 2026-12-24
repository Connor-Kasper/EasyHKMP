// Added 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Threading;
using System.Xml;
using Hkmp.Logging;

namespace Hkmp.Networking;

/// <summary>
/// A port that the router of this network passes on to this computer, so that players can join over the internet without
/// Steam. It uses UPnP, which most home routers have. The port closes when hosting stops, and by itself after at most an
/// hour if the game crashes.
/// </summary>
internal sealed class RouterPort {
    /// <summary>
    /// Where routers listen for programs that look for them. Not constant, so it can be tested without a router.
    /// </summary>
    private static IPEndPoint _searchAddress = new(IPAddress.Parse("239.255.255.250"), 1900);

    /// <summary>
    /// The time in milliseconds to wait for routers to answer the search.
    /// </summary>
    private const int SearchTime = 2500;

    /// <summary>
    /// The time in milliseconds to wait for the answer to a request.
    /// </summary>
    private const int RequestTime = 4000;

    /// <summary>
    /// The longest time in milliseconds that quitting the game waits for the router.
    /// </summary>
    private const int QuitTime = 1500;

    /// <summary>
    /// The time in seconds after which the router closes the port if we do not ask again.
    /// </summary>
    private const int LeaseTime = 3600;

    /// <summary>
    /// The time in milliseconds between asking the router to keep the port open.
    /// </summary>
    private const int RenewTime = LeaseTime * 1000 / 3;

    /// <summary>
    /// The number of ports to try if the router already uses one for something else.
    /// </summary>
    private const int MaxPorts = 5;

    /// <summary>
    /// The largest answer of a router that is read, in characters.
    /// </summary>
    private const int MaxAnswerLength = 512 * 1024;

    /// <summary>
    /// The error code of routers that can only open ports until they are told to close them.
    /// </summary>
    private const int OnlyPermanentLeases = 725;

    /// <summary>
    /// The services of routers that can open ports.
    /// </summary>
    private static readonly string[] ServiceTypes = [
        "urn:schemas-upnp-org:service:WANIPConnection:",
        "urn:schemas-upnp-org:service:WANPPPConnection:"
    ];

    private static readonly string[] SearchTargets = [
        "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
        "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
        "urn:schemas-upnp-org:service:WANIPConnection:1",
        "urn:schemas-upnp-org:service:WANPPPConnection:1"
    ];

    /// <summary>
    /// The ports that are open, or being closed in the background.
    /// </summary>
    private static readonly HashSet<RouterPort> OpenPorts = [];

    /// <summary>
    /// Lock for opening, renewing and closing ports, which has to happen in order.
    /// </summary>
    private static readonly object RequestLock = new();

    /// <summary>
    /// How many threads are opening a port right now.
    /// </summary>
    private static int _openingCount;

    /// <summary>
    /// Whether the game quits, so that no more ports may be opened.
    /// </summary>
    private static volatile bool _isQuitting;

    private readonly Service _service;
    private readonly int _internalPort;
    private Timer _renewTimer;
    private bool _closed;

    /// <summary>
    /// The address of this network on the internet.
    /// </summary>
    public IPAddress Address { get; }

    /// <summary>
    /// The port on the side of the internet.
    /// </summary>
    public int Port { get; }

    /// <summary>
    /// A service of a router that can open ports.
    /// </summary>
    private sealed class Service {
        /// <summary>
        /// Where to send requests.
        /// </summary>
        public Uri Url;

        public string Type;

        /// <summary>
        /// The address of this computer in the network of the router.
        /// </summary>
        public IPAddress LocalAddress;
    }

    /// <summary>
    /// The answer of a router that it did not do what it was asked.
    /// </summary>
    private sealed class RouterException(int code, string message) : Exception(message) {
        public int Code { get; } = code;
    }

    private RouterPort(Service service, int internalPort, IPAddress address, int port, bool renew) {
        _service = service;
        _internalPort = internalPort;
        Address = address;
        Port = port;

        if (renew) {
            _renewTimer = new Timer(_ => Renew(), null, RenewTime, RenewTime);
        }

        lock (OpenPorts) {
            OpenPorts.Add(this);
        }
    }

    /// <summary>
    /// Ask the router to pass on a port to this computer. Takes a few seconds, so not for the main thread.
    /// </summary>
    /// <param name="internalPort">The port on this computer.</param>
    /// <returns>The port, which the caller has to close, or null with the message to show to the player.</returns>
    public static (RouterPort Port, string Error) Open(int internalPort) {
        var services = FindServices();
        if (services.Count == 0) {
            Logger.Info("No router that can open ports");
            return (null, "Your router does not let games open a port.\nLet a friend host instead, or turn on UPnP in the router.");
        }

        var isShared = false;
        foreach (var service in services) {
            try {
                var answer = Request(service, "GetExternalIPAddress");
                if (answer == null ||
                    !IPAddress.TryParse(GetValue(answer, "NewExternalIPAddress"), out var address)) {
                    continue;
                }

                if (!IsPublic(address)) {
                    // The provider has another router in between, which we cannot ask
                    Logger.Info("The router has no address of its own on the internet");
                    isShared = true;
                    continue;
                }

                RouterPort port;
                Interlocked.Increment(ref _openingCount);
                try {
                    lock (RequestLock) {
                        port = OpenPort(service, internalPort, address);
                    }

                    if (_isQuitting) {
                        port.Close();
                    }
                } finally {
                    Interlocked.Decrement(ref _openingCount);
                }

                Logger.Info($"The router passes on port {port.Port} to port {internalPort}");
                return (port, null);
            } catch (Exception e) {
                Logger.Warn($"The router did not open a port: {e.Message}");
            }
        }

        return (null, isShared
            ? "Your internet provider shares one address between homes,\nso nobody can reach you. Let a friend host instead."
            : "Your router did not open a port.\nLet a friend host instead, or turn on UPnP in the router.");
    }

    /// <summary>
    /// Close the port in the background. Can be called more than once.
    /// </summary>
    public void Close() {
        new Thread(() => {
            try {
                lock (RequestLock) {
                    if (_closed) {
                        return;
                    }

                    _closed = true;
                    _renewTimer?.Dispose();
                    _renewTimer = null;

                    // Hosting again can open the same port before this one is closed
                    lock (OpenPorts) {
                        if (OpenPorts.Any(other => !other._closed && other.Port == Port)) {
                            return;
                        }
                    }

                    DeleteMapping(_service, Port);
                }

                Logger.Info($"The router closed port {Port}");
            } catch (Exception e) {
                Logger.Warn($"The router did not close port {Port}: {e.Message}");
            } finally {
                lock (OpenPorts) {
                    OpenPorts.Remove(this);
                }
            }
        }) { IsBackground = true }.Start();
    }

    /// <summary>
    /// Close all ports and wait a moment for the router, for when the game quits.
    /// </summary>
    public static void CloseAll() {
        _isQuitting = true;

        lock (OpenPorts) {
            foreach (var port in OpenPorts) {
                port.Close();
            }
        }

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < QuitTime) {
            lock (OpenPorts) {
                if (OpenPorts.Count == 0 && _openingCount == 0) {
                    return;
                }
            }

            Thread.Sleep(20);
        }
    }

    /// <summary>
    /// Whether an address can be reached from the internet.
    /// </summary>
    internal static bool IsPublic(IPAddress address) {
        if (address.AddressFamily != AddressFamily.InterNetwork) {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] switch {
            0 or 10 or 127 or >= 224 => false,
            100 => bytes[1] is < 64 or > 127,
            169 => bytes[1] != 254,
            172 => bytes[1] is < 16 or > 31,
            192 => bytes[1] != 168 && !(bytes[1] == 0 && bytes[2] is 0 or 2),
            198 => bytes[1] is not (18 or 19),
            _ => true
        };
    }

    private void Renew() {
        try {
            lock (RequestLock) {
                if (!_closed) {
                    AddMapping(_service, _internalPort, Port, LeaseTime);
                }
            }
        } catch (Exception e) {
            Logger.Warn($"The router did not keep port {Port} open: {e.Message}");
        }
    }

    private static RouterPort OpenPort(Service service, int internalPort, IPAddress address) {
        var random = new Random();
        var leaseTime = LeaseTime;
        for (var i = 1;; i++) {
            // The same number as on this computer if possible, so that it is easy to recognize in the router
            var port = i == 1 ? internalPort : random.Next(20000, 60000);
            if (_isQuitting) {
                throw new OperationCanceledException("The game quits");
            }

            try {
                try {
                    AddMapping(service, internalPort, port, leaseTime);
                } catch (RouterException e) when (e.Code == OnlyPermanentLeases && leaseTime != 0) {
                    leaseTime = 0;
                    AddMapping(service, internalPort, port, leaseTime);
                }

                return new RouterPort(service, internalPort, address, port, leaseTime != 0);
            } catch (RouterException e) when (i < MaxPorts) {
                Logger.Info($"The router did not open port {port}: {e.Message}");
            } catch (Exception e) when (e is not RouterException) {
                // No answer in time, but the router may have opened the port anyway
                try {
                    DeleteMapping(service, port);
                } catch (Exception deleteException) {
                    Logger.Info($"The router did not close port {port} either: {deleteException.Message}");
                }

                throw;
            }
        }
    }

    private static void AddMapping(Service service, int internalPort, int port, int leaseTime) => Request(
        service, "AddPortMapping",
        ("NewRemoteHost", ""),
        ("NewExternalPort", port.ToString()),
        ("NewProtocol", "UDP"),
        ("NewInternalPort", internalPort.ToString()),
        ("NewInternalClient", service.LocalAddress.ToString()),
        ("NewEnabled", "1"),
        ("NewPortMappingDescription", "Easy HKMP"),
        ("NewLeaseDuration", leaseTime.ToString())
    );

    private static void DeleteMapping(Service service, int port) => Request(
        service, "DeletePortMapping",
        ("NewRemoteHost", ""), ("NewExternalPort", port.ToString()), ("NewProtocol", "UDP")
    );

    #region Finding routers

    /// <summary>
    /// Find the services of all routers in the networks of this computer.
    /// </summary>
    private static List<Service> FindServices() {
        var services = new List<Service>();
        foreach (var (url, localAddress) in Search()) {
            try {
                services.AddRange(ReadServices(url, localAddress));
            } catch (Exception e) {
                Logger.Info($"Could not read what the device at {url.Host} can do: {e.Message}");
            }
        }

        return services;
    }

    /// <summary>
    /// Ask all networks of this computer for routers, and return where they describe themselves.
    /// </summary>
    private static List<(Uri Url, IPAddress LocalAddress)> Search() {
        var sockets = new List<(Socket Socket, IPAddress Address)>();
        var found = new List<(Uri Url, IPAddress LocalAddress)>();

        try {
            foreach (var address in GetLocalAddresses()) {
                Socket socket = null;
                try {
                    socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    socket.Bind(new IPEndPoint(address, 0));
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
                    foreach (var target in SearchTargets) {
                        var message = Encoding.ASCII.GetBytes(
                            "M-SEARCH * HTTP/1.1\r\n" +
                            $"HOST: {_searchAddress}\r\n" +
                            "MAN: \"ssdp:discover\"\r\n" +
                            "MX: 1\r\n" +
                            $"ST: {target}\r\n\r\n"
                        );
                        socket.SendTo(message, _searchAddress);
                    }

                    sockets.Add((socket, address));
                } catch (SocketException e) {
                    Logger.Debug($"Cannot look for a router from {address}: {e.SocketErrorCode}");
                    socket?.Close();
                }
            }

            var buffer = new byte[4096];
            var stopwatch = Stopwatch.StartNew();
            while (sockets.Count > 0 && stopwatch.ElapsedMilliseconds < SearchTime) {
                var isIdle = true;
                foreach (var (socket, localAddress) in sockets) {
                    if (socket.Available == 0) {
                        continue;
                    }

                    isIdle = false;
                    EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    int length;
                    try {
                        length = socket.ReceiveFrom(buffer, ref sender);
                    } catch (SocketException) {
                        continue;
                    }

                    var location = Encoding.ASCII.GetString(buffer, 0, length).Split('\n')
                        .Select(line => line.Trim())
                        .Where(line => line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))
                        .Select(line => line.Substring("LOCATION:".Length).Trim())
                        .FirstOrDefault();

                    // Only devices that describe themselves, so that nobody can make us open other pages
                    if (Uri.TryCreate(location, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp &&
                        url.Host == ((IPEndPoint) sender).Address.ToString() && found.All(other => other.Url != url)) {
                        found.Add((url, localAddress));
                    }
                }

                if (isIdle) {
                    // Routers answer within a second. Once one did, the others only get a moment longer
                    if (found.Count > 0 && stopwatch.ElapsedMilliseconds > SearchTime / 2) {
                        break;
                    }

                    Thread.Sleep(20);
                }
            }
        } finally {
            foreach (var (socket, _) in sockets) {
                socket.Close();
            }
        }

        return found;
    }

    private static IEnumerable<IPAddress> GetLocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(network => network.OperationalStatus == OperationalStatus.Up &&
                          (network.NetworkInterfaceType != NetworkInterfaceType.Loopback ||
                           IPAddress.IsLoopback(_searchAddress.Address)))
        // Networks with a way to the internet first
        .OrderByDescending(network => network.GetIPProperties().GatewayAddresses.Count)
        .SelectMany(network => network.GetIPProperties().UnicastAddresses)
        .Select(address => address.Address)
        .Where(address => address.AddressFamily == AddressFamily.InterNetwork &&
                          IPAddress.IsLoopback(address) == IPAddress.IsLoopback(_searchAddress.Address));

    /// <summary>
    /// Read which services for opening ports a device has.
    /// </summary>
    private static IEnumerable<Service> ReadServices(Uri url, IPAddress localAddress) {
        var request = CreateRequest(url);
        using var response = request.GetResponse();
        var document = ReadXml(response);

        foreach (XmlNode node in document.SelectNodes("//*[local-name()='service']")!) {
            var type = GetValue(node, "serviceType");
            var path = GetValue(node, "controlURL");
            if (type == null || path == null || !ServiceTypes.Any(type.StartsWith) ||
                !Uri.TryCreate(url, path, out var controlUrl) || controlUrl.Host != url.Host ||
                controlUrl.Scheme != Uri.UriSchemeHttp) {
                continue;
            }

            yield return new Service { Url = controlUrl, Type = type, LocalAddress = localAddress };
        }
    }

    #endregion

    #region Requests

    /// <summary>
    /// Ask a router to do something.
    /// </summary>
    /// <returns>The answer, or null if the router did it but its answer can't be read.</returns>
    private static XmlDocument Request(Service service, string action, params (string Name, string Value)[] arguments) {
        var body = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?>\r\n" +
            "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" " +
            "s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>" +
            $"<u:{action} xmlns:u=\"{SecurityElement.Escape(service.Type)}\">" +
            string.Concat(arguments.Select(argument =>
                $"<{argument.Name}>{SecurityElement.Escape(argument.Value)}</{argument.Name}>")) +
            $"</u:{action}></s:Body></s:Envelope>\r\n"
        );

        var request = CreateRequest(service.Url);
        request.Method = "POST";
        request.ContentType = "text/xml; charset=\"utf-8\"";
        request.ContentLength = body.Length;
        request.Headers.Add("SOAPAction", $"\"{service.Type}#{action}\"");

        try {
            using (var stream = request.GetRequestStream()) {
                stream.Write(body, 0, body.Length);
            }

            using var response = request.GetResponse();
            try {
                return ReadXml(response);
            } catch (XmlException) {
                return null;
            }
        } catch (WebException e) when (e.Response != null) {
            using var response = e.Response;
            string code = null;
            string description = null;
            try {
                var document = ReadXml(response);
                code = GetValue(document, "errorCode");
                description = GetValue(document, "errorDescription");
            } catch (XmlException) {
                // Not every router explains what is wrong
            }

            int.TryParse(code, out var number);
            throw new RouterException(number, $"{action}: {number} {description ?? e.Message}");
        }
    }

    private static HttpWebRequest CreateRequest(Uri url) {
        var request = (HttpWebRequest) WebRequest.Create(url);
        request.Proxy = null;
        request.KeepAlive = false;
        request.AllowAutoRedirect = false;
        request.Timeout = RequestTime;
        request.ReadWriteTimeout = RequestTime;
        // Many routers do not know this part of HTTP
        request.ServicePoint.Expect100Continue = false;

        return request;
    }

    private static XmlDocument ReadXml(WebResponse response) {
        using var stream = response.GetResponseStream();
        using var streamReader = new StreamReader(stream!, Encoding.UTF8);
        var buffer = new char[MaxAnswerLength];
        var length = streamReader.ReadBlock(buffer, 0, buffer.Length);
        // Some routers send characters that are not allowed, like zeros at the end
        var text = new string(buffer, 0, length);
        text = new string(text.Select(c => c < ' ' && c is not ('\t' or '\r' or '\n') ? ' ' : c).ToArray()).Trim();

        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });

        var document = new XmlDocument { XmlResolver = null };
        document.Load(reader);
        return document;
    }

    /// <summary>
    /// Get the text of the first element with the given name, or null.
    /// </summary>
    private static string GetValue(XmlNode node, string name) =>
        node.SelectSingleNode($".//*[local-name()='{name}']")?.InnerText.Trim();

    #endregion
}
