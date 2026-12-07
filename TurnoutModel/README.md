# Turnout model baseline

This command-line tool trains a logistic-regression baseline using SQL Server
history, evaluates later elections, and scores a supplied list of eligible
voters. It estimates turnout, not candidate preference. It does not create or
modify database tables.

## Important data limitations

* Training and evaluation use **only existing** `VoterElectionHistory` rows,
  including explicit `Voted = 0` rows. Missing rows are never assumed to be
  nonvotes. The user must verify that both labels and eligibility are correct
  and that this recorded population is representative. The existing Ohio
  loader derives `Voted` from a party lookup; audit its mapping first.
* Only Ohio voters registered by the prediction cutoff and strictly before the
  election are included. Current registration dates may have changed since
  earlier elections; this and the absence of removed voters can bias historical
  training. The user is responsible for historical eligibility and coverage.
* Voter geography is deliberately excluded: the current voter record is not a
  historical snapshot. Prior election history may itself have been corrected
  after the cutoff. The schema has no availability timestamps, so the tool
  assumes prior election records were available before the cutoff. Verify
  this assumption or supply a point-in-time database snapshot.
* The cutoff defaults to 30 days before the election. Features are election
  type and level, age at the cutoff, earlier turnout counts and rate, and the
  latest non-null party from an earlier vote. Only elections strictly before
  the cutoff and after the current registration date are included as history.
  Party is an observed historical ballot affiliation, not a vote choice.
* Training is limited to elections through 2024. The cutoff for a scored or
  evaluated election must be after the training end date. Do not tune the
  model using the post-2024 holdout; use earlier time-based splits to tune.
* The returned probabilities are not guaranteed calibrated. Compare Brier
  score, log loss, calibration bins, turnout rates, and results by election
  before any operational use. The report includes a baseline Brier score using
  the overall turnout rate in the training rows.
  Results apply to the selected, recorded population, not necessarily everyone
  eligible. This is a baseline rather than a validated production model.

## Setup

Install Python 3.10 or later, a Microsoft ODBC driver for SQL Server, and the
Python dependencies:

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
pip install -r TurnoutModel/requirements.txt
```

Set `ELECTIONEER_CONNECTION_STRING` in the environment to an ODBC connection
string for the Electioneer database. Use an encrypted connection and a
read-only SQL account with `SELECT` on `dbo.Voter`, `dbo.Elections` and
`dbo.VoterElectionHistory`; prediction also needs permission to create and
populate a session-local temporary table. Avoid saving credentials in scripts
or shell history.

The queries can be expensive on a statewide database. An index on
`VoterElectionHistory(VoterKey, ElectionId)` including `Voted` and
`PartyAffiliation` is a useful candidate; review its impact with the database
administrator before creating it. Duplicate voter/election history rows cause
an error rather than being silently counted twice.

## Commands

From the repository root:

```powershell
python TurnoutModel/turnout.py train --start 2016-01-01 --end 2024-12-31 --days 30 --model turnout.joblib
python TurnoutModel/turnout.py evaluate --start 2025-03-01 --end 2026-12-31 --model turnout.joblib
python TurnoutModel/turnout.py predict --model turnout.joblib --election-id 123 --candidates eligible.csv --output predictions.csv
```

For `predict`, `eligible.csv` must contain one column named `VoterKey` and one
unique key per voter. Supply only voters known to be eligible for that
particular election as of the cutoff. The tool checks the registration date,
but cannot determine local-election eligibility or reconstruct the rolls.
The election must already exist in `dbo.Elections`. Prediction does not read
the target election's turnout or party affiliation. Output has `VoterKey`,
`ElectionId`, and `Probability`; an existing output file is not overwritten.

The model is trained incrementally in chronological order and uses feature
hashing to bound memory. Exact results depend on the input data and installed
dependency versions. Train and run with the same Python and package versions.
Only load model files from trusted sources: joblib deserialization can execute
code. Keep models, candidate files, and predictions in protected storage and
out of source control; prediction files identify individual voters.

Run the focused tests with:

```powershell
python -m unittest discover -s TurnoutModel -p "test_*.py"
```
