using System.Globalization;

namespace Cronista.Core.Programaciones;

/// <summary>
/// Pone en palabras las expresiones cron que se usan de verdad ("cada 5 minutos", "todos los días a las 02:00", "de lunes
/// a viernes a las 08:30"). Lo que no reconoce se muestra como "Según la expresión cron ...": mejor eso que una frase
/// que no diga lo mismo que la expresión.
/// </summary>
internal static class DescriptorDeCron
{
    private static readonly string[] Dias = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];

    private static readonly string[] AbreviaturasDeDias = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"];

    private static readonly string[] Meses =
    [
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];

    private static readonly string[] AbreviaturasDeMeses =
        ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    public static string Describir(string expresion, string zona)
    {
        var limpia = (expresion ?? "").Trim();
        var texto = Texto(limpia) ?? $"Según la expresión cron {limpia}";
        return $"{texto} ({zona})";
    }

    private static string? Texto(string expresion)
    {
        var campos = expresion.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (campos.Length == 1 && expresion.StartsWith('@'))
        {
            return Atajo(expresion.ToLowerInvariant());
        }

        // Con 6 campos los segundos van primero.
        if (campos.Length == 6)
        {
            var segundos = campos[0];
            campos = campos[1..];
            if (campos.All(campo => campo == "*"))
            {
                if (segundos == "*")
                {
                    return "Cada segundo";
                }

                if (Paso(segundos) is { } cada)
                {
                    return cada == 1 ? "Cada segundo" : $"Cada {cada} segundos";
                }
            }

            if (segundos != "0")
            {
                return null;
            }
        }

        return campos.Length == 5 ? CincoCampos(campos[0], campos[1], campos[2], campos[3], campos[4]) : null;
    }

    private static string? CincoCampos(string minuto, string hora, string diaDelMes, string mes, string diaDeLaSemana)
    {
        if (minuto == "*" && hora == "*" && diaDelMes == "*" && mes == "*" && diaDeLaSemana == "*")
        {
            return "Cada minuto";
        }

        if (hora == "*" && diaDelMes == "*" && mes == "*" && diaDeLaSemana == "*")
        {
            if (Paso(minuto) is { } cada)
            {
                return cada == 1 ? "Cada minuto" : $"Cada {cada} minutos";
            }

            return Numero(minuto, 0, 59) is { } m ? EnElMinuto("Cada hora", m) : null;
        }

        if (diaDelMes == "*" && mes == "*" && diaDeLaSemana == "*" && Numero(minuto, 0, 59) is { } minutoFijo
            && Paso(hora) is { } cadaHoras)
        {
            return EnElMinuto(cadaHoras == 1 ? "Cada hora" : $"Cada {cadaHoras} horas", minutoFijo);
        }

        if (Numero(minuto, 0, 59) is not { } mm || Numero(hora, 0, 23) is not { } hh)
        {
            return null;
        }

        var reloj = $"{hh:00}:{mm:00}";
        if (diaDelMes == "*" && mes == "*")
        {
            return diaDeLaSemana == "*"
                ? $"Todos los días a las {reloj}"
                : DiasEnPalabras(diaDeLaSemana) is { } dias ? $"{dias} a las {reloj}" : null;
        }

        if (diaDeLaSemana != "*" || Numero(diaDelMes, 1, 31) is not { } dia)
        {
            return null;
        }

        if (mes == "*")
        {
            return $"El día {dia} de cada mes a las {reloj}";
        }

        return Mes(mes) is { } nombreDelMes ? $"El {dia} de {nombreDelMes} a las {reloj}" : null;
    }

    private static string EnElMinuto(string frecuencia, int minuto) =>
        minuto == 0 ? $"{frecuencia}, en punto" : $"{frecuencia}, en el minuto {minuto}";

    private static string? Atajo(string atajo) => atajo switch
    {
        "@yearly" or "@annually" => "El 1 de enero a las 00:00",
        "@monthly" => "El día 1 de cada mes a las 00:00",
        "@weekly" => "Los domingos a las 00:00",
        "@daily" or "@midnight" => "Todos los días a las 00:00",
        "@hourly" => "Cada hora, en punto",
        "@every_minute" => "Cada minuto",
        "@every_second" => "Cada segundo",
        _ => null,
    };

    /// <summary>El <c>n</c> de <c>*/n</c>, o <c>null</c> si el campo no tiene esa forma.</summary>
    private static int? Paso(string campo) =>
        campo.StartsWith("*/", StringComparison.Ordinal)
        && int.TryParse(campo.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var paso)
        && paso > 0
            ? paso
            : null;

    private static int? Numero(string campo, int minimo, int maximo) =>
        int.TryParse(campo, NumberStyles.None, CultureInfo.InvariantCulture, out var numero) && numero >= minimo && numero <= maximo
            ? numero
            : null;

    private static string? Mes(string campo)
    {
        if (Numero(campo, 1, 12) is { } numero)
        {
            return Meses[numero - 1];
        }

        var posicion = Array.IndexOf(AbreviaturasDeMeses, campo.ToUpperInvariant());
        return posicion >= 0 ? Meses[posicion] : null;
    }

    private static string? DiasEnPalabras(string campo)
    {
        var dias = new SortedSet<int>();
        foreach (var parte in campo.Split(','))
        {
            var extremos = parte.Split('-');
            if (extremos.Length is < 1 or > 2 || Dia(extremos[0]) is not { } primero)
            {
                return null;
            }

            var ultimo = extremos.Length == 2 ? Dia(extremos[1]) : primero;
            if (ultimo is not { } fin || fin < primero)
            {
                return null;
            }

            for (var dia = primero; dia <= fin; dia++)
            {
                dias.Add(dia % 7);
            }
        }

        var lista = dias.ToArray();
        if (lista.SequenceEqual([1, 2, 3, 4, 5]))
        {
            return "De lunes a viernes";
        }

        if (lista.Length >= 3 && lista[^1] - lista[0] == lista.Length - 1)
        {
            return $"De {Dias[lista[0]]} a {Dias[lista[^1]]}";
        }

        var plurales = lista.Select(dia => Plural(Dias[dia])).ToArray();
        return plurales.Length == 1
            ? $"Los {plurales[0]}"
            : $"Los {string.Join(", ", plurales[..^1])} y {plurales[^1]}";
    }

    /// <summary>De 0 a 7 (el domingo vale 0 y 7) o la abreviatura en inglés: <c>MON</c>.</summary>
    private static int? Dia(string texto)
    {
        if (Numero(texto, 0, 7) is { } numero)
        {
            return numero;
        }

        var posicion = Array.IndexOf(AbreviaturasDeDias, texto.ToUpperInvariant());
        return posicion >= 0 ? posicion : null;
    }

    private static string Plural(string dia) => dia.EndsWith('s') ? dia : dia + "s";
}
