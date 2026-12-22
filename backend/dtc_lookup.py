import sqlite3
from pathlib import Path

_DB_PATH = Path(__file__).parent / "bmw.sqlite"
_conn = None


def _get_conn():
    global _conn
    if _conn is not None:
        return _conn
    if not _DB_PATH.exists():
        return None
    _conn = sqlite3.connect(str(_DB_PATH), check_same_thread=False)
    _conn.row_factory = sqlite3.Row
    return _conn


def lookup_dtc(code: str) -> str:
    """
    Returns a human-readable description for a standard OBD-II DTC code
    (format Pxxxx, Cxxxx, Bxxxx, Uxxxx) using the generic_dtc table from
    bmw-unified-db, which contains 3,071 ISO 15031 / SAE J2012 codes.

    Note: english_dtc in this database uses internal BMW hex location
    codes (e.g. 0x930900), not OBD-II string codes, so it is not
    applicable for what an ELM327 adapter reports. The generic_dtc
    table is the correct layer for standard OBD-II codes.

    Returns the description if found, or the raw code if not found
    or if the database is not available.
    """
    conn = _get_conn()
    if conn is None:
        return code
    try:
        row = conn.execute(
            "SELECT description FROM generic_dtc WHERE code = ? LIMIT 1",
            (code.upper(),),
        ).fetchone()
        if row:
            return row["description"]
    except Exception:
        pass
    return code


def is_db_available() -> bool:
    return _DB_PATH.exists()
