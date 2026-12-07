# Preprocessing Data

The program has two independent commands. Run `parse` first; it does not connect to SQL Server:

```text
PreprocessingData parse -i <input-directory> -o <output-directory>
PreprocessingData load -i <output-directory> -c <connection-string>
```

Parsing creates four UTF-8, pipe-delimited files for each input file, preserving subdirectories. Fields are quoted and embedded quotes are doubled. Input and output directories must not overlap. Input files must have the expected 46 voter columns followed by election headers. Use a fresh output directory to avoid loading stale files from an earlier run.

* `*.Voter.txt`: voter fields.
* `*.ElectionData.txt`: voter ID, election name, and registration flag.
* `*.Elections.txt`: election names, dates, and types.
* `*.VoterCheck.txt`: voter ID, registration date, and election record count.

The `load` command reads each complete set of files and uses `SqlBulkCopy` directly against `staging.OhioElections`, `staging.OhioVoterLoad`, `staging.OhioVoterElectionRecord`, and `staging.OhioVoterElectionCount`. These tables must match the staging schema; the JSON stored procedures are no longer required. Column mappings exclude identity columns, dates are sent as typed values where the destination uses `date`, and oversized strings are rejected rather than truncated. Empty strings in voter fields and election history are preserved.

Loading reuses one SQL connection and flushes a batch after 5,000 voters or 50,000 history records, whichever comes first (a single voter's history stays together). Each voter batch writes voters, history, and per-voter counts in one transaction. Election batches are committed separately. Bulk copies request table locks, so schedule loads away from competing staging-table writers/readers; each bulk-copy operation has a 120-second timeout.

Loading appends by default, including election catalogs from each file set; it does not deduplicate or provide resumable retries. Pass `--clear-existing` to truncate the four staging tables in one transaction before loading. Earlier committed batches remain if a later batch fails; clear and reload as appropriate. For the provided staging schema, the database user needs `SELECT` and `INSERT` on the four staging tables (and `ALTER` on them for truncation). No indexes, recovery settings, or schema changes are required.

Do not edit or move individual files in a set. Use the same date culture for parsing and loading, since the original voter dates are retained.

The previous `-l` log argument was unused and has been removed. The old combined invocation must be replaced with the two commands above. Keep connection strings out of scripts and shell history where possible.
