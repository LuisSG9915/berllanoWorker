/* ============================================================================
   Procedimientos de huella del worker sobre dbo.cat_nomina_trabajadores
   (bases donde el PWA ya usa /api/biometria: clave_empleado nvarchar, status 2 = baja).
   Para CBERP con cat_nomina_trabajadores_ps usar el script del Checador
   (berllanoChecador\deploy\01-preparar-bd.sql).

   Desde esta version el worker solo ejecuta procedimientos: hay que correr este
   script ANTES de actualizar el worker en esas sucursales.
   ============================================================================ */
SET NOCOUNT ON;
GO

IF OBJECT_ID('dbo.huella_padron', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_padron AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_padron
AS
BEGIN
    SET NOCOUNT ON;
    SELECT LTRIM(RTRIM(t.clave_empleado)) AS clave_empleado,
           LTRIM(RTRIM(t.nombre))         AS nombre,
           0                              AS sucursal,      -- esta tabla no tiene sucursal
           t.huella
    FROM dbo.cat_nomina_trabajadores t WITH (NOLOCK)
    WHERE t.status <> 2 AND t.huella IS NOT NULL AND DATALENGTH(t.huella) > 0;
END
GO

IF OBJECT_ID('dbo.huella_obtener', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_obtener AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_obtener
    @clave_empleado nvarchar(20)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT t.huella
    FROM dbo.cat_nomina_trabajadores t WITH (NOLOCK)
    WHERE t.clave_empleado = @clave_empleado AND t.status <> 2
      AND t.huella IS NOT NULL AND DATALENGTH(t.huella) > 0;
END
GO

IF OBJECT_ID('dbo.huella_empleado_activo', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_empleado_activo AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_empleado_activo
    @clave_empleado nvarchar(20)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT LTRIM(RTRIM(t.nombre)) AS nombre
    FROM dbo.cat_nomina_trabajadores t WITH (NOLOCK)
    WHERE t.clave_empleado = @clave_empleado AND t.status <> 2;
END
GO

IF OBJECT_ID('dbo.huella_guardar', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_guardar AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_guardar
    @clave_empleado nvarchar(20),
    @huella         varbinary(max)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.cat_nomina_trabajadores
    SET huella = @huella, huella_foto = @huella
    WHERE clave_empleado = @clave_empleado;
    SELECT @@ROWCOUNT AS filas;
END
GO

IF OBJECT_ID('dbo.huella_borrar', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_borrar AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_borrar
    @clave_empleado nvarchar(20)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.cat_nomina_trabajadores
    SET huella = NULL, huella_foto = NULL
    WHERE clave_empleado = @clave_empleado;
    SELECT @@ROWCOUNT AS filas;
END
GO

IF OBJECT_ID('dbo.huella_trabajadores', 'P') IS NULL EXEC('CREATE PROCEDURE dbo.huella_trabajadores AS RETURN 0;');
GO
ALTER PROCEDURE dbo.huella_trabajadores
    @sucursal int,
    @todas    bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    -- Sin columna de sucursal: se listan todos los activos.
    SELECT LTRIM(RTRIM(t.clave_empleado)) AS clave_empleado,
           LTRIM(RTRIM(t.nombre))         AS nombre,
           CASE WHEN t.huella IS NULL OR DATALENGTH(t.huella) = 0 THEN 0 ELSE 1 END AS tiene_huella
    FROM dbo.cat_nomina_trabajadores t WITH (NOLOCK)
    WHERE t.status <> 2
    ORDER BY t.nombre;
END
GO

IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'cberp14')
BEGIN
    GRANT EXECUTE ON dbo.huella_padron          TO cberp14;
    GRANT EXECUTE ON dbo.huella_obtener         TO cberp14;
    GRANT EXECUTE ON dbo.huella_empleado_activo TO cberp14;
    GRANT EXECUTE ON dbo.huella_guardar         TO cberp14;
    GRANT EXECUTE ON dbo.huella_borrar          TO cberp14;
    GRANT EXECUTE ON dbo.huella_trabajadores    TO cberp14;
END
GO
