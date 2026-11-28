-- Recursos del worker para Berllano sucursal 97 caja 1 (PC-PRUEBAS-C2 / 192.168.100.54)
-- Ejecutar en: cberpFerandi (la BD del worker). Idempotente.
USE cberpFerandi;
GO
DECLARE @emp int = 1, @suc int = 97, @caja int = 1,
        @equipo varchar(50) = 'PC-PRUEBAS-C2',
        @ip varchar(50) = '192.168.100.54',
        @host varchar(100) = 'win-81avr1hmbne.local';

INSERT INTO dbo.cat_RecursosWorker
    (IdEmpresa, IdSucursal, Equipo, Recurso, IpWorker, HostWorker, Puerto, NombreDispositivoLocal, Activo, Caja)
SELECT @emp, @suc, @equipo, r.Recurso, @ip, @host, 5000, r.Nombre, 1, @caja
FROM (VALUES ('Tickets',         'generic'),
             ('Documentos',      'Microsoft Print to PDF'),
             ('TerminalBanorte', '192.168.100.81')) AS r(Recurso, Nombre)
WHERE NOT EXISTS (SELECT 1 FROM dbo.cat_RecursosWorker x
                  WHERE x.IdEmpresa = @emp AND x.IdSucursal = @suc
                    AND x.Caja = @caja AND x.Recurso = r.Recurso);

SELECT * FROM dbo.cat_RecursosWorker WHERE IdSucursal = @suc;
