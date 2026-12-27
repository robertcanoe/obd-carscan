namespace ObdCarScan.Diagnostics.Profile;

/// <summary>Formato del perfil local, con los datos de los dos coches.</summary>
public static class ProfileSchema
{
    /// <summary>Se incrementa cuando cambia el formato: un perfil antiguo se vuelve a generar.</summary>
    public const int Version = 4;

    public const string Sql = """
        CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE variant(
            sgbd TEXT PRIMARY KEY, ecu_name TEXT NOT NULL, revision TEXT, comment TEXT,
            immature INTEGER NOT NULL, fingerprint TEXT NOT NULL, services INTEGER NOT NULL, extended_groups TEXT,
            protocol TEXT NOT NULL);
        -- variant_index: dos bytes en la serie E y tres en la F.
        CREATE TABLE routing(
            address INTEGER NOT NULL, variant_index INTEGER NOT NULL, family TEXT, sgbd TEXT NOT NULL,
            chassis TEXT NOT NULL, ecu_group TEXT);
        -- kind: fault, info, symptom (genérico, por los 4 bits bajos del estado) o type (propio de la variante).
        CREATE TABLE text(sgbd TEXT NOT NULL, kind TEXT NOT NULL, code INTEGER NOT NULL, text TEXT NOT NULL);
        -- Qué texto «type» corresponde a cada bit de síntoma (1, 2, 4 u 8) de cada avería.
        CREATE TABLE fault_type(sgbd TEXT NOT NULL, code INTEGER NOT NULL, bit INTEGER NOT NULL, type INTEGER NOT NULL);
        -- Significado del byte de tipo ampliado, por máscara de bits y en el orden de BMW.
        CREATE TABLE extended_type(sgbd TEXT NOT NULL, position INTEGER NOT NULL, mask TEXT NOT NULL, text TEXT NOT NULL);
        -- uws: identificadores separados por comas; -1 marca una referencia que no se puede decodificar.
        CREATE TABLE env_list(sgbd TEXT NOT NULL, code INTEGER, uws TEXT NOT NULL);
        CREATE TABLE env_def(
            sgbd TEXT NOT NULL, uw INTEGER NOT NULL, name TEXT NOT NULL, unit TEXT, type TEXT NOT NULL,
            little_endian INTEGER NOT NULL, list_table TEXT, mul REAL NOT NULL, div REAL NOT NULL, off REAL NOT NULL,
            bytes INTEGER);
        CREATE TABLE detail_layout(sgbd TEXT NOT NULL, field TEXT NOT NULL, present INTEGER NOT NULL);
        CREATE TABLE param(
            sgbd TEXT NOT NULL, name TEXT NOT NULL, id INTEGER NOT NULL, type TEXT NOT NULL,
            little_endian INTEGER NOT NULL, unit TEXT, mul REAL NOT NULL, div REAL NOT NULL, off REAL NOT NULL,
            description TEXT NOT NULL);
        CREATE TABLE list_entry(sgbd TEXT NOT NULL, list TEXT NOT NULL, value INTEGER NOT NULL, text TEXT NOT NULL);
        CREATE TABLE cbs_kind(sgbd TEXT NOT NULL, number INTEGER NOT NULL, short TEXT NOT NULL, name TEXT NOT NULL);
        CREATE TABLE supplier(sgbd TEXT NOT NULL, code INTEGER NOT NULL, name TEXT NOT NULL);
        CREATE TABLE pcode(code INTEGER PRIMARY KEY, string TEXT NOT NULL, text TEXT NOT NULL);
        CREATE INDEX ix_routing ON routing(address, variant_index);
        CREATE INDEX ix_text ON text(sgbd);
        CREATE INDEX ix_fault_type ON fault_type(sgbd);
        CREATE INDEX ix_extended ON extended_type(sgbd);
        CREATE INDEX ix_env_list ON env_list(sgbd);
        CREATE INDEX ix_env_def ON env_def(sgbd);
        CREATE INDEX ix_detail ON detail_layout(sgbd);
        CREATE INDEX ix_param ON param(sgbd);
        CREATE INDEX ix_list ON list_entry(sgbd);
        CREATE INDEX ix_cbs ON cbs_kind(sgbd);
        CREATE INDEX ix_supplier ON supplier(sgbd);
        """;
}
