-- V034: Fase 6A. Origen DOCUMENTO en egr.egreso: el egreso al costo de las líneas no cobradas de una factura
-- o recibo (decisión 1 del usuario, 2026-12-07): un egreso por documento, en la categoría de sistema
-- "Consumo de insumos". EGR-01 (Fase 7) lo mostrará como consumo.
-- El CHECK no se puede modificar en PostgreSQL: se quita y se vuelve a crear en la misma transacción.
-- El DROP CONSTRAINT lo autorizó el usuario de forma explícita para esta sentencia (2026-12-07). Esta
-- migración no lleva nada más, para que la marca no cubra otras sentencias.

ALTER TABLE egr.egreso DROP CONSTRAINT ck_egreso_origen /* autorizado */;

ALTER TABLE egr.egreso
    ADD CONSTRAINT ck_egreso_origen CHECK (origen IN ('MANUAL', 'COMPRA', 'CONSUMO', 'DOCUMENTO'));

COMMENT ON TABLE egr.egreso IS
    'Egresos por sucursal: MANUAL (EGR-01, Fase 7), COMPRA (INV-02, Fase 5B), CONSUMO (EGR-02, Fase 7) y '
    'DOCUMENTO (líneas no cobradas de una factura o recibo, Fase 6). Nada se borra: se anulan. La fecha es la '
    'del gasto (en una compra, la de la factura del proveedor).';
