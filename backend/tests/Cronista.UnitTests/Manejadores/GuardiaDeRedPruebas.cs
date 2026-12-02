using System.Net;
using System.Net.Sockets;
using System.Text;
using Cronista.Core.Red;

namespace Cronista.UnitTests.Manejadores;

public class GuardiaDeRedPruebas
{
    private static Func<string, CancellationToken, Task<IPAddress[]>> Resuelve(params string[] direcciones) =>
        (_, _) => Task.FromResult(direcciones.Select(IPAddress.Parse).ToArray());

    [Theory]
    // Direcciones de internet.
    [InlineData("8.8.8.8", true)]
    [InlineData("1.1.1.1", true)]
    [InlineData("93.184.216.34", true)]
    [InlineData("172.15.255.255", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("100.128.0.1", true)]
    [InlineData("198.20.0.1", true)]
    [InlineData("2001:4860:4860::8888", true)]
    [InlineData("2606:4700:4700::1111", true)]
    // El propio equipo, redes privadas, enlace local y reservadas.
    [InlineData("127.0.0.1", false)]
    [InlineData("127.255.255.254", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("10.255.255.255", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("169.254.0.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("100.127.255.255", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("192.0.2.1", false)]
    [InlineData("198.51.100.7", false)]
    [InlineData("203.0.113.5", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("240.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fd12:3456:789a::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("2001:db8::1", false)]
    // Una IPv4 escondida dentro de una IPv6 se juzga por la IPv4.
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("::ffff:169.254.169.254", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("2002:7f00:1::1", false)]
    [InlineData("2002:a9fe:a9fe::1", false)]
    [InlineData("2002:808:808::1", true)]
    public void Clasifica_las_direcciones(string direccion, bool esPublica)
    {
        Assert.Equal(esPublica, GuardiaDeRed.EsDireccionPublica(IPAddress.Parse(direccion)));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("10.1.2.3")]
    [InlineData("[::1]")]
    [InlineData("::1")]
    public async Task Una_direccion_escrita_como_numero_se_rechaza(string host)
    {
        var guardia = new GuardiaDeRed();

        await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync(host, default));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost.")]
    [InlineData("LOCALHOST")]
    public async Task Un_nombre_que_apunta_al_propio_equipo_se_rechaza(string host)
    {
        var guardia = new GuardiaDeRed(resolver: Resuelve("127.0.0.1", "::1"));

        var error = await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync(host, default));

        Assert.Contains("Http:HostsPermitidos", error.Message);
    }

    [Fact]
    public async Task Un_nombre_publico_se_permite()
    {
        var guardia = new GuardiaDeRed(resolver: Resuelve("93.184.216.34"));

        var direcciones = await guardia.ResolverPermitidasAsync("example.com", default);

        Assert.Equal([IPAddress.Parse("93.184.216.34")], direcciones);
    }

    [Fact]
    public async Task Un_host_de_la_lista_se_permite_aunque_apunte_a_una_red_privada()
    {
        var guardia = new GuardiaDeRed(["api"], Resuelve("172.18.0.3"));

        Assert.Equal([IPAddress.Parse("172.18.0.3")], await guardia.ResolverPermitidasAsync("api", default));
        Assert.Equal([IPAddress.Parse("172.18.0.3")], await guardia.ResolverPermitidasAsync("API", default));
    }

    [Fact]
    public async Task Estar_en_la_lista_solo_vale_para_ese_nombre()
    {
        var guardia = new GuardiaDeRed(["api"], Resuelve("172.18.0.3"));

        await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync("otro", default));
        await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync("api.evil.example", default));
    }

    [Fact]
    public async Task Una_respuesta_mezclada_de_direcciones_publicas_y_privadas_se_rechaza_completa()
    {
        var guardia = new GuardiaDeRed(resolver: Resuelve("93.184.216.34", "10.0.0.5"));

        await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync("mezclado.example", default));
    }

    [Fact]
    public async Task Cada_conexion_vuelve_a_resolver_y_revisar_el_nombre_asi_el_DNS_rebinding_no_la_esquiva()
    {
        // Un DNS malicioso contesta una dirección pública la primera vez (cuando alguien validaría) y una interna la segunda.
        var llamadas = 0;
        var guardia = new GuardiaDeRed(resolver: (_, _) =>
            Task.FromResult(new[] { IPAddress.Parse(Interlocked.Increment(ref llamadas) == 1 ? "93.184.216.34" : "169.254.169.254") }));

        Assert.NotEmpty(await guardia.ResolverPermitidasAsync("rebinding.example", default));
        await Assert.ThrowsAsync<DireccionNoPermitidaException>(() => guardia.ResolverPermitidasAsync("rebinding.example", default));
    }

    [Fact]
    public async Task Un_nombre_sin_direcciones_es_un_error_de_red_y_no_una_direccion_rechazada()
    {
        var guardia = new GuardiaDeRed(resolver: (_, _) => Task.FromResult(Array.Empty<IPAddress>()));

        await Assert.ThrowsAsync<SocketException>(() => guardia.ResolverPermitidasAsync("nada.example", default));
    }

    [Fact]
    public async Task Con_HttpClient_la_guardia_corta_la_conexion_antes_de_enviar_nada()
    {
        using var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        var conexiones = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var cliente = await escucha.AcceptTcpClientAsync();
                Interlocked.Increment(ref conexiones);
            }
        });

        var guardia = new GuardiaDeRed();
        using var cliente = new HttpClient(new SocketsHttpHandler { ConnectCallback = guardia.ConectarAsync, UseProxy = false });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => cliente.GetAsync($"http://127.0.0.1:{puerto}/"));

        Assert.IsType<DireccionNoPermitidaException>(error.InnerException);
        Assert.Equal(0, conexiones);
    }

    [Fact]
    public async Task Con_HttpClient_un_host_permitido_si_conecta()
    {
        using var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using var cliente = await escucha.AcceptTcpClientAsync();
            await using var flujo = cliente.GetStream();
            var lectura = new byte[4096];
            _ = await flujo.ReadAsync(lectura);
            await flujo.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"));
        });

        var guardia = new GuardiaDeRed(["127.0.0.1"]);
        using var http = new HttpClient(new SocketsHttpHandler { ConnectCallback = guardia.ConectarAsync, UseProxy = false });

        var respuesta = await http.GetStringAsync($"http://127.0.0.1:{puerto}/");

        Assert.Equal("ok", respuesta);
    }
}
