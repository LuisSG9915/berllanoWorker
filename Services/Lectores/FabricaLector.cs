using berllanoWorker.Interfaces;

namespace berllanoWorker.Services.Lectores;

// Crea la implementacion del lector para una marca. La marca la decide
// LectorConfigurable (cat_RecursosWorker de db_pos, o Biometria:Marca de respaldo).
// Para agregar otra marca: crear una clase que implemente ILectorHuella y sumarla al switch.
public static class FabricaLector
{
    public static string Normalizar(string? marca)
        => string.IsNullOrWhiteSpace(marca) ? "digitalpersona" : marca.Trim().ToLowerInvariant() switch
        {
            "digitalpersona" or "digital persona" or "uareu" or "u.are.u" or "u.are.u 4500" => "digitalpersona",
            var otra => otra,
        };

    public static ILectorHuella Crear(string marca, IServiceProvider sp)
        => Normalizar(marca) switch
        {
            "digitalpersona" => new DigitalPersonaLector(sp.GetRequiredService<ILogger<DigitalPersonaLector>>()),
            _ => new LectorNoDisponible(marca,
                $"La marca de lector '{marca}' no esta soportada por este worker (revise cat_RecursosWorker, recurso LectorHuella)."),
        };
}
