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

The `load` command reads each complete set of files and calls the existing `staging.ProcessElections` and `staging.ProcessData` procedures using the same JSON batches as before. Those procedures must already exist in the target database. Loading appends by default; pass `--clear-existing` to truncate the four staging tables first. A failed load can leave partial database changes; clear and reload as appropriate. Do not edit or move individual files in a set. Use the same date culture for parsing and loading, since the original voter dates are retained.

The previous `-l` log argument was unused and has been removed. The old combined invocation must be replaced with the two commands above. Keep connection strings out of scripts and shell history where possible.
