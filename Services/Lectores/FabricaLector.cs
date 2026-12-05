using berllanoWorker.Interfaces;

namespace berllanoWorker.Services.Lectores;

// Crea la implementacion del lector para una marca. La marca la decide
// LectorConfigurable (cat_RecursosWorker de db_pos, o Biometria:Marca de respaldo).
// Para agregar otra marca: crear una clase que implemente ILectorHuella y sumarla al switch.
public static class FabricaLector
{
    // Acepta la marca o el nombre del dispositivo como lo muestra Windows
    // (ej. "U.are.U® 4500 Fingerprint Reader").
    public static string Normalizar(string? marca)
    {
        if (string.IsNullOrWhiteSpace(marca)) return "digitalpersona";
        var m = marca.Trim().ToLowerInvariant();
        return m.Contains("digitalpersona") || m.Contains("digital persona") || m.Contains("u.are.u") || m.Contains("uareu")
            ? "digitalpersona"
            : m;
    }

    public static ILectorHuella Crear(string marca, IServiceProvider sp)
        => Normalizar(marca) switch
        {
            "digitalpersona" => new DigitalPersonaLector(sp.GetRequiredService<ILogger<DigitalPersonaLector>>()),
            _ => new LectorNoDisponible(marca,
                $"La marca de lector '{marca}' no esta soportada por este worker (revise cat_RecursosWorker, recurso LectorHuella)."),
        };
}
