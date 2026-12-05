# Paradox reader (reference)

`px.py` reads the Borland Paradox tables used by IDS Charting (`*.DB` + `*.MB` blobs).
It is a reverse-engineering aid and the reference for the C# implementation.

    python3 px.py <table.DB> [rows]

Prints the schema and the first rows. BLOB fields are returned as raw bytes.
Price blobs are little-endian int32 `(low, high)` pairs, value = price x 10000.
