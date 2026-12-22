using Datgly.Core;

namespace Datgly.Tests;

/// <summary>
/// How often a search in one language finds a note written in the other. The Spanish notes are the ones agents logged in
/// the test project; the queries and the English notes were written for this test.
/// </summary>
public class CrossLanguageSearchTests
{
    private sealed record Case(string Goal, string Attempt, string Cause, string[] SameLanguage, string[] OtherLanguage);

    private static readonly Case[] Spanish =
    [
        new("Agregar EF Core Sqlite, Design y Mvc.Testing a proyectos net10.0 con dotnet add package",
            "dotnet add package sin versión: toma la última (11.0.1), que solo admite net11.0. Fijé -v 10.0.16 y compiló",
            "NuGet ya publica 11.x como última; para net10.0 hay que fijar la versión 10.x con -v.",
            ["agregar un paquete de NuGet al proyecto net10.0", "fijar la versión de EF Core Sqlite"],
            ["add a NuGet package to the net10.0 project", "pin the version of the EF Core package"]),
        new("Listar invitaciones pendientes ordenadas por fecha con EF Core SQLite",
            "OrderBy(i => i.CreatedAt) sobre DateTimeOffset en la consulta: el endpoint respondió 500. Moví el orden a memoria",
            "El proveedor SQLite no traduce ORDER BY sobre DateTimeOffset; la prueba solo mostró un 500 genérico",
            ["ordenar la consulta por fecha en SQLite", "listar las invitaciones ordenadas por fecha"],
            ["sort the query by date in SQLite", "list pending invitations ordered by date"]),
        new("Editar archivos de src/Sync con sed en Git Bash sin cambiar los fines de línea",
            "Tras sed -i, contar CR/LF contra HEAD con tr y restaurar con dos2unix",
            "unix2dos dejó el diff reescrito entero; además el BOM UTF-8 hace fallar un sed anclado con ^ en la línea 1.",
            ["editar varios archivos con sed", "cambiar los fines de línea de un archivo"],
            ["edit several files with sed", "keep the line endings when changing a file"]),
        new("Generar vectores criptográficos v2 para docs/vectores.json en esta PC",
            "Usar python en Bash; se cambió por un script C# de un solo archivo ejecutado con dotnet run gen.cs (AesGcm)",
            "Python no está instalado (solo el alias de Microsoft Store). Con el SDK .NET 11 basta dotnet run archivo.cs",
            ["ejecutar un script de python", "generar los vectores criptográficos"],
            ["run a python script", "generate the crypto test vectors"]),
        new("Desbloquear la bóveda propia con contraseña tras una rotación de llave",
            "tras derivar kv1, pedir contraseña de llaves, desenvolver GET /vaults/{id}/key y re-cifrar pendientes antes de sync",
            "La llave derivada solo es keyVersion 1; tras rotar la llave es aleatoria y solo llega envuelta.",
            ["rotar la llave de la bóveda", "desbloquear con contraseña después de rotar"],
            ["rotate the vault key", "unlock with the password after a key rotation"]),
    ];

    private static readonly Case[] English =
    [
        new("Upload large files to the server", "Raise the request body size limit to 200 MB", "The proxy rejected the request before the app saw it",
            ["upload a file to the server"], ["subir un archivo grande al servidor"]),
        new("Fix the slow startup of the app", "Load the settings in the background", "Reading the settings blocked the main thread",
            ["the app has a slow startup"], ["arreglar el arranque lento de la aplicación"]),
        new("Run the database migration on deploy", "Retry the connection for 30 seconds", "The database container was not ready",
            ["run the migration of the database"], ["ejecutar la migración de la base de datos"]),
        new("Show the user name on the login screen", "Cache the user in memory after login", "The screen was built before the user loaded",
            ["show the user on the login screen"], ["mostrar el nombre del usuario en la pantalla de inicio de sesión"]),
        new("Delete expired sessions every night", "Use a scheduled job with a lock", "Two servers deleted the same rows",
            ["delete the expired sessions"], ["borrar las sesiones vencidas"]),
    ];

    /// <summary>Written after the word list of TechnicalTerms was closed, to see how it does with cases it was not made for.</summary>
    private static readonly Case[] Later =
    [
        new("Reducir el tamaño de la imagen de Docker", "Usar una compilación en dos etapas y copiar solo el resultado", "La imagen llevaba el SDK completo",
            ["reducir la imagen de Docker"], ["make the Docker image smaller", "reduce the size of the Docker image"]),
        new("Evitar que se dupliquen los correos de bienvenida", "Guardar una marca antes de enviar el correo", "La cola entrega el mensaje dos veces",
            ["correos de bienvenida duplicados"], ["welcome emails are sent twice", "avoid duplicate welcome emails"]),
        new("Mostrar las fechas en la zona horaria del usuario", "Convertir en el navegador y no en el servidor", "El servidor está en UTC",
            ["mostrar la fecha en la zona horaria del usuario"], ["show dates in the time zone of the user", "convert the date to the user time zone"]),
        new("Paginate the list of orders", "Use the last id instead of an offset", "The offset query got slower on every page",
            ["paginate the order list"], ["paginar la lista de pedidos", "la consulta de la lista se vuelve lenta en cada página"]),
        new("Keep the websocket connection alive", "Send a ping every 20 seconds", "The load balancer closes idle connections",
            ["keep the websocket connection open"], ["mantener viva la conexión websocket", "el balanceador cierra las conexiones inactivas"]),
        new("Parse the CSV file with accents", "Read the file as Windows-1252", "The export of the bank is not UTF-8",
            ["parse a CSV file with accents"], ["leer el archivo CSV con acentos", "el archivo del banco no está en UTF-8"]),
    ];

    /// <summary>Tasks that none of the notes is about: anything they find is noise.</summary>
    private static readonly string[] Unrelated =
    [
        "cambiar el color del botón cancelar", "change the cancel button color", "traducir los textos del menú al portugués",
        "translate the menu texts to Portuguese", "agregar un gráfico de ventas al tablero", "add a sales chart to the dashboard",
        "escribir la documentación de la API", "write the documentation of the API", "imprimir la factura en PDF", "print the invoice as PDF",
    ];

    private static AttemptRecord Record(Case c) => new() { Goal = c.Goal, Attempt = c.Attempt, Cause = c.Cause, Outcome = AttemptOutcome.Worked };

    private static (int Hits, int Total) Measure(Case[] cases, Func<Case, string[]> queries)
    {
        var all = Spanish.Concat(English).Concat(Later).Select(c => (Case: c, Record: Record(c))).ToList();
        var records = all.Select(x => x.Record).ToList();
        var pairs = all.Where(x => cases.Contains(x.Case)).SelectMany(x => queries(x.Case).Select(q => (x.Record.ShortId, Query: q))).ToList();
        return (pairs.Count(p => AttemptSearch.Find(records, p.Query, null, new Dictionary<string, string>()).Contains(p.ShortId)), pairs.Count);
    }

    private static int Noise()
    {
        var records = Spanish.Concat(English).Concat(Later).Select(Record).ToList();
        return Unrelated.Count(q => AttemptSearch.Find(records, q, null, new Dictionary<string, string>()) != AttemptSearch.NoResults);
    }

    [Fact]
    public void SameLanguage_FindsEveryNote()
    {
        Assert.Equal((10, 10), Measure(Spanish, c => c.SameLanguage));
        Assert.Equal((5, 5), Measure(English, c => c.SameLanguage));
        Assert.Equal((6, 6), Measure(Later, c => c.SameLanguage));
    }

    /// <summary>Without the word list these were 4 of 10, 0 of 5 and 0 of 12.</summary>
    [Fact]
    public void OtherLanguage_FindsMostNotes()
    {
        Assert.True(Measure(Spanish, c => c.OtherLanguage).Hits >= 10);
        Assert.True(Measure(English, c => c.OtherLanguage).Hits >= 4);
        Assert.True(Measure(Later, c => c.OtherLanguage).Hits >= 9);
    }

    [Fact]
    public void UnrelatedTasks_FindNothing() => Assert.Equal(0, Noise());
}
