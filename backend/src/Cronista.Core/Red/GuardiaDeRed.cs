using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Cronista.Core.Red;

/// <summary>La dirección a la que apuntaba el destino de una tarea no se permite (una red privada, el propio equipo...).</summary>
public sealed class DireccionNoPermitidaException(string mensaje) : Exception(mensaje);

/// <summary>
/// Protección contra SSRF (que una tarea haga llamar al trabajador a donde no debe: <c>127.0.0.1</c>, la red interna, la
/// dirección de metadatos de la nube). Solo se conecta con un host de la lista de permitidos o con direcciones públicas. La
/// revisión ocurre <b>al conectar</b>, sobre las direcciones que devolvió el DNS, y no antes sobre el nombre: así un DNS
/// que contesta una cosa al validar y otra al conectar (DNS rebinding) no la esquiva.
/// </summary>
public sealed class GuardiaDeRed
{
    private readonly HashSet<string> _hostsPermitidos;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolver;

    /// <param name="hostsPermitidos">Nombres a los que se puede conectar aunque apunten a una red privada (por ejemplo, <c>api</c> dentro de Docker).</param>
    /// <param name="resolver">Cómo se resuelve un nombre; por omisión, el DNS del sistema. Las pruebas ponen uno propio.</param>
    public GuardiaDeRed(IEnumerable<string>? hostsPermitidos = null, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        _hostsPermitidos = new HashSet<string>(
            (hostsPermitidos ?? []).Select(NormalizarHost).Where(host => host.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        _resolver = resolver ?? ((host, cancelacion) => Dns.GetHostAddressesAsync(host, cancelacion));
    }

    /// <summary>La política que se pasa a <see cref="SocketsHttpHandler.ConnectCallback"/>.</summary>
    public async ValueTask<Stream> ConectarAsync(SocketsHttpConnectionContext contexto, CancellationToken cancelacion)
    {
        var direcciones = await ResolverPermitidasAsync(contexto.DnsEndPoint.Host, cancelacion);

        Exception? ultimoError = null;
        foreach (var direccion in direcciones)
        {
            var socket = new Socket(direccion.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(direccion, contexto.DnsEndPoint.Port), cancelacion);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException excepcion)
            {
                socket.Dispose();
                ultimoError = excepcion;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException($"No se pudo conectar con {contexto.DnsEndPoint.Host}.", ultimoError);
    }

    /// <summary>
    /// Las direcciones a las que se puede conectar para <paramref name="host"/>. Si alguna de las que devuelve el DNS no es
    /// pública (y el host no está en la lista), se rechaza todo el nombre: una respuesta mezclada es sospechosa.
    /// </summary>
    /// <exception cref="DireccionNoPermitidaException">El host apunta a una dirección que no se permite.</exception>
    public async Task<IReadOnlyList<IPAddress>> ResolverPermitidasAsync(string host, CancellationToken cancelacion)
    {
        var nombre = NormalizarHost(host);
        var direcciones = IPAddress.TryParse(nombre, out var literal) ? [literal] : await _resolver(nombre, cancelacion);
        if (direcciones.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        if (_hostsPermitidos.Contains(nombre))
        {
            return direcciones;
        }

        var noPermitida = direcciones.FirstOrDefault(direccion => !EsDireccionPublica(direccion));
        if (noPermitida is not null)
        {
            throw new DireccionNoPermitidaException(
                $"El host {nombre} apunta a {noPermitida}, una dirección privada, local o reservada que no se permite. "
                + "Si es un servicio propio, agrégalo a Http:HostsPermitidos en la configuración del trabajador.");
        }

        return direcciones;
    }

    /// <summary>Si la dirección es de internet (unicast global) y no de una red privada, del propio equipo, de enlace local ni reservada.</summary>
    public static bool EsDireccionPublica(IPAddress direccion)
    {
        if (direccion.IsIPv4MappedToIPv6)
        {
            direccion = direccion.MapToIPv4();
        }

        var bytes = direccion.GetAddressBytes();
        return direccion.AddressFamily switch
        {
            AddressFamily.InterNetwork => EsPublicaV4(bytes),
            AddressFamily.InterNetworkV6 => EsPublicaV6(bytes),
            _ => false,
        };
    }

    private static bool EsPublicaV4(ReadOnlySpan<byte> b) => !(
        b[0] == 0                                         // 0.0.0.0/8: "esta red"
        || b[0] == 10                                     // 10.0.0.0/8: privada
        || (b[0] == 100 && (b[1] & 0xC0) == 64)           // 100.64.0.0/10: espacio compartido de los proveedores (CGNAT)
        || b[0] == 127                                    // 127.0.0.0/8: el propio equipo
        || (b[0] == 169 && b[1] == 254)                   // 169.254.0.0/16: enlace local, incluida la dirección de metadatos de la nube
        || (b[0] == 172 && (b[1] & 0xF0) == 16)           // 172.16.0.0/12: privada
        || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)   // 192.0.0.0/24 y 192.0.2.0/24: protocolo y documentación
        || (b[0] == 192 && b[1] == 88 && b[2] == 99)      // 192.88.99.0/24: relevo 6to4
        || (b[0] == 192 && b[1] == 168)                   // 192.168.0.0/16: privada
        || (b[0] == 198 && b[1] is 18 or 19)              // 198.18.0.0/15: pruebas de rendimiento
        || (b[0] == 198 && b[1] == 51 && b[2] == 100)     // 198.51.100.0/24: documentación
        || (b[0] == 203 && b[1] == 0 && b[2] == 113)      // 203.0.113.0/24: documentación
        || b[0] >= 224);                                  // 224.0.0.0/4 multidifusión, 240.0.0.0/4 reservada y 255.255.255.255

    private static bool EsPublicaV6(ReadOnlySpan<byte> b)
    {
        // Solo 2000::/3 (unicast global) puede ser una dirección de internet. Todo lo demás (::, ::1, fc00::/7, fe80::/10,
        // ff00::/8, ::/96...) no lo es.
        if ((b[0] & 0xE0) != 0x20)
        {
            // Excepción: el prefijo de NAT64 (64:ff9b::/96) es de otra familia, pero lleva una IPv4 dentro.
            return b[..4].SequenceEqual(new byte[] { 0x00, 0x64, 0xFF, 0x9B }) && b[4..12].IndexOfAnyExcept((byte)0) < 0
                && EsPublicaV4(b[12..]);
        }

        // 2001:db8::/32 documentación, 2001::/32 Teredo y 2001:10::/28 ORCHID: no son destinos de internet.
        if (b[0] == 0x20 && b[1] == 0x01 && ((b[2] == 0x0D && b[3] == 0xB8) || (b[2] == 0x00 && b[3] == 0x00) || (b[2] == 0x00 && (b[3] & 0xF0) == 0x10)))
        {
            return false;
        }

        // 2002::/16 es 6to4: lleva una IPv4 en los bytes 2 a 5, y se juzga por ella.
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            return EsPublicaV4(b[2..6]);
        }

        return true;
    }

    /// <summary>Quita los corchetes de una IPv6 y el punto final de un nombre completo (<c>localhost.</c> es <c>localhost</c>).</summary>
    private static string NormalizarHost(string host) => host.Trim().Trim('[', ']').TrimEnd('.');
}
