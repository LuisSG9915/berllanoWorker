
ALTER PROCEDURE [dbo].[sp_ticket_banorte] (
    @folio int, @caja int, @suc int, @autorizacion nvarchar(50),
    @secuencia int, @referencia_transaccion nvarchar(20), @tipo_pago INT,
    @num_terminal nvarchar(50), @total float, @expiracion_tarjeta nvarchar(20),
    @tipo_tarjeta_v nvarchar(20), @banco_plastico nvarchar(20) = 'BANORTE',
    @american nvarchar(20) = '', @tipo_trans nvarchar(20) = 'Venta',
    @num_control nvarchar(50) = '1232131',
    @estado_autorizacion nvarchar(20) = 'Declinad EMV',
    @referencia_original nvarchar(20) = 'DS', @tipo_tarj nvarchar(20) = '',
    @pin bit = 0, @fecha_tran nvarchar(20) = '',
    @tarjeta_referida nvarchar(5) = '', @tags_EMV nvarchar(max) = ''
)
AS
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @ID55 nvarchar(50);
DECLARE @ID52 nvarchar(50);
DECLARE @05 nvarchar(10);
DECLARE @80 nvarchar(10);
DECLARE @250 float;
DECLARE @TipoTarjeta nvarchar(50);
DECLARE @Credito nvarchar(50);
DECLARE @Debito nvarchar(50);
DECLARE @importe float;
DECLARE @cashback nvarchar(max);
DECLARE @tipo_operacion nvarchar(50);
DECLARE @cashback_num FLOAT = 0;
DECLARE @monto_cashback decimal(18,2);

SET @05 = '05';
SET @80 = '80';
SET @250 = 250;

SET @importe = (SELECT TOP 1 importe FROM detalle_ventas_pagos
    WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
      AND sucursal = @suc AND num_autorizacion = @autorizacion
      AND ref_financiera = @referencia_transaccion);

SET @ID55 = (SELECT TOP 1 id55 FROM detalle_ventas_pagos
    WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
      AND sucursal = @suc AND num_autorizacion = @autorizacion);

SET @ID52 = (SELECT TOP 1 id52 FROM detalle_ventas_pagos
    WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
      AND sucursal = @suc AND num_autorizacion = @autorizacion);

SET @TipoTarjeta = (SELECT TOP 1 id18 FROM detalle_ventas_pagos
    WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
      AND sucursal = @suc AND num_autorizacion = @autorizacion);

SET @tipo_operacion = (SELECT TOP 1 descripcion FROM cat_tipos_formas_pagos
    WHERE tipo = @tipo_pago AND sucursal = @suc);

SET @cashback = (SELECT TOP 1 id19 FROM detalle_ventas_pagos
    WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
      AND sucursal = @suc AND num_autorizacion = @autorizacion);

SET @monto_cashback = COALESCE(
    TRY_CONVERT(decimal(18,2), NULLIF(LTRIM(RTRIM(@cashback)), '')) / 100,
    0
);

-- Fix 2026-11-27: el worker usa GetDouble/GetString (no admite NULL).
-- Si falta un dato (p.ej. sucursal sin cat_sucursales/T_DatosFiscalesSucursal)
-- la linea sale en blanco en vez de NULL.
SELECT CAST(CONS AS float) AS CONS, ISNULL(TIPO, 'NORMAL') AS TIPO, ISNULL(LINEA, '') AS LINEA
FROM (
SELECT CAST(1 AS float) AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('B A N O R T E', 28) AS LINEA
UNION
SELECT 1.1 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen(@tipo_trans, 28) AS LINEA
UNION
SELECT 2.1 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('AFILIACION: ' + ISNULL((SELECT TOP 1 id_afiliacion FROM t_banorte_usuarios WHERE caja = @caja AND sucursal = @suc), @num_terminal), 28) AS LINEA
UNION
SELECT 2 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen(' ', 28) AS LINEA
UNION
SELECT 3 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen((SELECT TOP 1 nombre FROM T_DatosFiscalesMatriz), 28) AS LINEA
UNION
SELECT 4 AS CONS, 'NORMAL' AS TIPO, DBO.STR_CEN('PERSONAS FISICAS CON ACT.', 28) AS LINEA
UNION
SELECT 5 AS CONS, 'NORMAL' AS TIPO, DBO.STR_CEN('EMPRESARIALES Y PROFESIONALES', 28) AS LINEA
UNION
SELECT 6 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen((SELECT TOP 1 rfc FROM T_DatosFiscalesMatriz), 28) AS LINEA
UNION
SELECT 7 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen((SELECT TOP 1 nombre FROM cat_sucursales WHERE cve_sucursal = @suc), 28) AS LINEA
UNION
SELECT 8 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen((SELECT TOP 1 calle + ' ' + num_exterior + ' COL. ' + Colonia FROM T_DatosFiscalesSucursal WHERE sucursal = @suc), 28) AS LINEA
UNION
SELECT 9 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen((SELECT TOP 1 municipio + ', ' + estado FROM T_DatosFiscalesSucursal WHERE sucursal = @suc), 28) AS LINEA
UNION
SELECT 9.2 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('TELEFONO: (228) 8 12 19 89', 28) AS LINEA
UNION
SELECT 9.3 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('Fecha: ' + FORMAT(GETDATE(), 'yyyy-MM-dd HH:mm'), 28) AS LINEA
UNION
SELECT 11 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen(@estado_autorizacion, 28) AS LINEA
UNION
SELECT 14 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen(' ', 28) AS LINEA
UNION
SELECT 15 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('*** ' + ISNULL(@tipo_operacion, 'TARJETA') + ' ***', 28) AS LINEA
UNION
SELECT 16 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen(' ', 28) AS LINEA
UNION
SELECT 18.0 AS CONS, 'NORMAL' AS TIPO, IIF(@referencia_original <> '', dbo.str_cen('', 40), dbo.str_cen('No. VENTA  : ' + CAST(@folio AS nvarchar(20)), 28)) AS LINEA
UNION
SELECT 18.1 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('No. TRANSACCION: ' + CAST(@num_control AS nvarchar(50)), 28) AS LINEA
UNION
SELECT 21 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('No. TERMINAL: ' + @num_terminal, 28) AS LINEA
UNION
SELECT 25 AS CONS, 'NORMAL' AS TIPO, IIF(@referencia_original <> '', dbo.str_cen('', 40),
    dbo.str_cen((SELECT TOP 1 'IMPORTE M.N.: ' + FORMAT(CAST(IMPORTE AS float), 'C')
                 FROM detalle_ventas_pagos
                 WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
                   AND sucursal = @suc AND num_autorizacion = @autorizacion
                   AND ref_financiera = @referencia_transaccion), 28)) AS LINEA
UNION
SELECT 25.1 AS CONS, 'NORMAL' AS TIPO,
    CASE WHEN @monto_cashback > 0
         THEN dbo.str_cen('MONTO CASHBACK: ' + FORMAT(@monto_cashback, 'C'), 40)
         ELSE ''
    END AS LINEA
UNION
SELECT 25.2 AS CONS, 'NORMAL' AS TIPO,
    CASE WHEN @monto_cashback > 0
         THEN dbo.str_cen('MONTO TOTAL: ' + FORMAT(COALESCE(@importe, 0) + @monto_cashback, 'C'), 40)
         ELSE ''
    END AS LINEA
UNION
SELECT 26 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('NOMBRE TARJETAHABIENTE  : ' +
    ISNULL((SELECT TOP 1 id51 FROM detalle_ventas_pagos
            WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
              AND sucursal = @suc AND num_autorizacion = @autorizacion
              AND ref_financiera = @referencia_transaccion), ''), 28) AS LINEA
UNION
SELECT 38 AS CONS, 'NORMAL' AS TIPO, IIF(@pin = 0, dbo.str_cen('________________________________________', 40), dbo.str_cen('AUTORIZADO CON', 40)) AS LINEA WHERE @importe > 0
UNION
SELECT 39 AS CONS, 'NORMAL' AS TIPO, IIF(@pin = 0, dbo.str_cen('FIRMA', 40), dbo.str_cen('FIRMA ELECTRONICA', 40)) AS LINEA WHERE @importe > 0
UNION
SELECT 40 AS CONS, 'NORMAL' AS TIPO,
    IIF(@referencia_original <> '',
        dbo.str_cen(('TARJETA ************' + @tarjeta_referida), 40),
        dbo.str_cen((LEFT(ISNULL((SELECT TOP 1 TARJETA FROM DETALLE_VENTAS_PAGOS
                                  WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja
                                    AND sucursal = @suc AND num_autorizacion = @autorizacion
                                    AND ref_financiera = @referencia_transaccion), '****'), 4) + '************'), 28)) AS LINEA
UNION
SELECT 41 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('FECHA EXPIRACION TARJETA: ' + @expiracion_tarjeta, 28) AS LINEA
UNION
SELECT 42 AS CONS, 'NORMAL' AS TIPO,
    IIF(ISNULL(@autorizacion, '') <> '',
        dbo.str_cen('AUTORIZACIÓN  : ' + ISNULL((SELECT TOP 1 num_autorizacion FROM detalle_ventas_pagos WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja AND sucursal = @suc AND num_autorizacion = @autorizacion AND ref_financiera = @referencia_transaccion), @autorizacion), 40),
        dbo.str_cen('DECLINADO POR: ' + ISNULL((SELECT TOP 1 leyenda_respuesta FROM detalle_ventas_pagos WHERE tipo_pago = @tipo_pago AND no_venta = @folio AND caja = @caja AND sucursal = @suc AND num_autorizacion = @autorizacion), 'DECLINADA'), 28)) AS LINEA
UNION
SELECT 43 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('REFERENCIA DE TRANSACCION: ' + @referencia_transaccion, 28) AS LINEA
UNION
SELECT 43.1 AS CONS, 'NORMAL' AS TIPO, IIF(@referencia_original <> '', dbo.str_cen('REFERENCIA ORIGINAL: ' + @referencia_original, 40), dbo.str_cen('', 28)) AS LINEA
UNION
SELECT 43.2 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq(CASE WHEN CHARINDEX('4F', @tags_EMV) > 0 THEN 'AID: ' + SUBSTRING(@tags_EMV, 5, 14) ELSE 'AID: ' END, 28) AS LINEA
UNION
SELECT 43.3 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq(CASE WHEN CHARINDEX('9505', @tags_EMV) > 0 THEN 'TVR: ' + SUBSTRING(@tags_EMV, CHARINDEX('9505', @tags_EMV) + 4, 10) ELSE 'TVR: ' END, 28) AS LINEA
UNION
SELECT 43.4 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq(CASE WHEN CHARINDEX('9B02', @tags_EMV) > 0 THEN 'TSI: ' + SUBSTRING(@tags_EMV, CHARINDEX('9B02', @tags_EMV) + 4, 4) ELSE 'TSI: ' END, 28) AS LINEA
UNION
SELECT 43.5 AS CONS, 'NORMAL' AS TIPO,
    dbo.str_izq(
        CASE WHEN CHARINDEX('9F12', @tags_EMV) > 0 AND LEN(@tags_EMV) >= CHARINDEX('9F12', @tags_EMV) + 5
             THEN 'APN: ' + CONVERT(varchar(50), master.sys.fn_cdc_hexstrtobin(SUBSTRING(@tags_EMV, CHARINDEX('9F12', @tags_EMV) + 6, CONVERT(int, CONVERT(varbinary, '0x' + SUBSTRING(@tags_EMV, CHARINDEX('9F12', @tags_EMV) + 4, 2), 1)) * 2)))
             ELSE 'APN: '
        END, 28) AS LINEA
UNION
SELECT 43.6 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('', 28) AS LINEA
UNION
SELECT 44 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq('MARCA TARJETA: ' + @tipo_tarjeta_v, 28) AS LINEA
UNION
SELECT 45 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq('TIPO TARJETA: ' + ISNULL(@TipoTarjeta, ''), 28) AS LINEA
UNION
SELECT 45.1 AS CONS, 'NORMAL' AS TIPO, dbo.str_izq('BANCO: ' + @banco_plastico, 28) AS LINEA
UNION
SELECT 45.2 AS CONS, 'NORMAL' AS TIPO, IIF(@american <> '', dbo.str_cen('MODO DE ENTRADA: ' + @american, 20), dbo.str_cen('', 28)) AS LINEA
UNION
SELECT 46 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('', 28) AS LINEA
UNION
SELECT 47 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('', 28) AS LINEA
UNION
SELECT 48 AS CONS, 'NORMAL' AS TIPO, dbo.str_cen('', 28) AS LINEA
UNION
SELECT 99 AS CONS, 'NORMAL' AS TIPO, CHAR(27) + CHAR(105) AS LINEA
UNION
SELECT 100 AS CONS, 'NORMAL' AS TIPO,
    CASE WHEN @monto_cashback > 0
         THEN CHAR(27) + CHAR(112) + CHAR(0) + CHAR(25) + CHAR(250)
         ELSE ''
    END AS LINEA
) AS t
ORDER BY CONS ASC;