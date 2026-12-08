"""Train, evaluate, and apply a chronological voter-turnout baseline."""

import argparse
import csv
import datetime as dt
import json
import math
import os
import sys
import tempfile
from collections import defaultdict
from pathlib import Path

import joblib
import numpy as np
import pyodbc
from sklearn.feature_extraction import FeatureHasher
from sklearn.linear_model import SGDClassifier


VERSION = 2
HASH_FEATURES = 2**15
BATCH_SIZE = 10000

# History is limited to elections before the prediction cutoff. The candidate
# population and labels are provided by the caller or verified history rows.
QUERY = """
SET NOCOUNT ON;
DECLARE @start date = ?, @end date = ?, @days int = ?, @as_of date = ?;
WITH targets AS (
    {targets}
)
SELECT t.VoterKey, t.ElectionId, e.ElectionDate, e.ElectionTypeId,
       e.ElectionLevelId, v.BirthDate, t.Voted,
       COALESCE(hist.PriorCount, 0), COALESCE(hist.PriorVoted, 0),
       party.PartyAffiliation, v.Residential_Zip, v.PrecinctKey
FROM targets t
JOIN dbo.Voter v ON v.VoterKey = t.VoterKey
JOIN dbo.Elections e ON e.ElectionId = t.ElectionId
OUTER APPLY (
    SELECT COUNT_BIG(*) AS PriorCount, COALESCE(SUM(CAST(h.Voted AS bigint)), 0) AS PriorVoted
    FROM dbo.VoterElectionHistory h
    JOIN dbo.Elections p ON p.ElectionId = h.ElectionId
    WHERE h.VoterKey = t.VoterKey AND p.StateCode = 'OH'
      AND p.ElectionDate < DATEADD(day, -@days, e.ElectionDate)
      AND (@as_of IS NULL OR p.ElectionDate <= @as_of)
      AND p.ElectionDate > v.StateRegistrationDate
) hist
OUTER APPLY (
    SELECT TOP (1) h.PartyAffiliation
    FROM dbo.VoterElectionHistory h
    JOIN dbo.Elections p ON p.ElectionId = h.ElectionId
    WHERE h.VoterKey = t.VoterKey AND p.StateCode = 'OH'
      AND p.ElectionDate < DATEADD(day, -@days, e.ElectionDate)
      AND (@as_of IS NULL OR p.ElectionDate <= @as_of)
      AND p.ElectionDate > v.StateRegistrationDate
      AND h.Voted = 1 AND h.PartyAffiliation IS NOT NULL
    ORDER BY p.ElectionDate DESC, p.ElectionId DESC
) party
WHERE e.StateCode = 'OH' AND v.SourceState = 'OH'
  AND e.ElectionDate BETWEEN @start AND @end
  AND v.StateRegistrationDate < e.ElectionDate
  AND v.StateRegistrationDate <= DATEADD(day, -@days, e.ElectionDate)
  AND (@as_of IS NULL OR v.StateRegistrationDate <= @as_of)
ORDER BY e.ElectionDate, e.ElectionId, t.VoterKey;
"""

HISTORY_TARGETS = """
    SELECT h.VoterKey, h.ElectionId, h.Voted
    FROM dbo.VoterElectionHistory h
"""
PREDICTION_TARGETS = """
    SELECT c.VoterKey, c.ElectionId, CAST(NULL AS bit) AS Voted
    FROM #Candidates c
"""


def parse_date(value):
    try:
        return dt.date.fromisoformat(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError("Use an ISO date (YYYY-MM-DD).") from exc


def feature_dict(row, days):
    voter, election, election_date, election_type, level, birth, voted, count, prior_voted, party = row[:10]
    cutoff = election_date - dt.timedelta(days=days)
    if birth and birth > cutoff:
        raise ValueError(f"Voter {voter} has a birth date after the prediction cutoff.")
    year = election_date.year
    cycle = "presidential" if year % 4 == 0 else "national" if year % 2 == 0 else "off"
    features = {
        "type=" + str(election_type): 1.0,
        "level=" + str(level): 1.0,
        "cycle=" + cycle: 1.0,
        "type_cycle=" + str(election_type) + ":" + cycle: 1.0,
        "party=" + (str(party) if party is not None else "unknown"): 1.0,
        "prior_count": math.log1p(count),
        "prior_voted": math.log1p(prior_voted),
        "prior_rate": prior_voted / count if count else 0.0,
        "no_prior_history": float(count == 0),
        "age_missing": float(birth is None),
    }
    if birth:
        age = cutoff.year - birth.year - ((cutoff.month, cutoff.day) < (birth.month, birth.day))
        features["age"] = age / 100.0
    return features


def validate_history(connection):
    cursor = connection.cursor()
    duplicate = cursor.execute("""
        SELECT TOP (1) h.VoterKey, h.ElectionId
        FROM dbo.VoterElectionHistory h
        JOIN dbo.Voter v ON v.VoterKey = h.VoterKey
        JOIN dbo.Elections e ON e.ElectionId = h.ElectionId
        WHERE v.SourceState = 'OH' AND e.StateCode = 'OH'
        GROUP BY h.VoterKey, h.ElectionId HAVING COUNT_BIG(*) > 1
    """).fetchone()
    if duplicate:
        raise ValueError(f"Duplicate history for voter {duplicate[0]}, election {duplicate[1]}.")


def batches(connection, targets, start, end, days, as_of=None):
    cursor = connection.cursor()
    cursor.execute(QUERY.format(targets=targets), start, end, days, as_of)
    while True:
        rows = cursor.fetchmany(BATCH_SIZE)
        if not rows:
            break
        yield rows


def matrix(rows, days):
    return FeatureHasher(n_features=HASH_FEATURES, input_type="dict").transform(
        feature_dict(row, days) for row in rows
    )


def connect():
    connection_string = os.environ.get("ELECTIONEER_CONNECTION_STRING")
    if not connection_string:
        raise ValueError("Set ELECTIONEER_CONNECTION_STRING before running the tool.")
    return pyodbc.connect(connection_string)


def train(connection, args):
    if args.end > dt.date(2024, 12, 31):
        raise ValueError("Training must end by 2024-12-31 to preserve the later holdout.")
    if Path(args.model).exists():
        raise ValueError("Model file already exists; choose a new path.")
    validate_history(connection)
    model = SGDClassifier(loss="log_loss", random_state=42, average=True)
    count = 0
    voters = 0
    classes_seen = set()
    for rows in batches(connection, HISTORY_TARGETS, args.start, args.end, args.days):
        labels = np.asarray([int(row[6]) for row in rows])
        classes_seen.update(labels.tolist())
        model.partial_fit(matrix(rows, args.days), labels, classes=np.array([0, 1]))
        count += len(rows)
        voters += int(labels.sum())
    if classes_seen != {0, 1}:
        raise ValueError("Training requires both verified voter and nonvoter labels.")
    with open(args.model, "xb") as file:
        joblib.dump({"version": VERSION, "model": model, "days": args.days,
                     "train_start": args.start.isoformat(), "train_end": args.end.isoformat(),
                     "rows": count, "baseline_rate": voters / count}, file)
    print(f"Trained on {count} verified history rows; model saved to {args.model}.")


def load_model(path):
    artifact = joblib.load(path)
    if artifact.get("version") != VERSION:
        raise ValueError("Unsupported model version.")
    return artifact


def require_future(artifact, start):
    cutoff = start - dt.timedelta(days=artifact["days"])
    if cutoff <= dt.date.fromisoformat(artifact["train_end"]):
        raise ValueError("The prediction cutoff must be after the training end date.")


def evaluate(connection, args):
    artifact = load_model(args.model)
    require_future(artifact, args.start)
    validate_history(connection)
    stats = defaultdict(lambda: {"count": 0, "voted": 0, "sum_probability": 0.0,
                                 "brier_sum": 0.0, "log_loss_sum": 0.0,
                                 "baseline_brier_sum": 0.0,
                                 "bins": defaultdict(lambda: [0, 0.0, 0])})
    for rows in batches(connection, HISTORY_TARGETS, args.start, args.end, artifact["days"]):
        probabilities = artifact["model"].predict_proba(matrix(rows, artifact["days"]))[:, 1]
        for row, probability in zip(rows, probabilities):
            key = f"{row[1]}:{row[2].isoformat()}"
            item = stats[key]
            label = int(row[6])
            p = float(probability)
            clipped = min(max(p, 1e-15), 1 - 1e-15)
            item["count"] += 1
            item["voted"] += label
            item["sum_probability"] += p
            item["brier_sum"] += (p - label) ** 2
            item["baseline_brier_sum"] += (artifact["baseline_rate"] - label) ** 2
            item["log_loss_sum"] -= label * math.log(clipped) + (1 - label) * math.log(1 - clipped)
            bucket = item["bins"][min(int(p * 10), 9)]
            bucket[0] += 1
            bucket[1] += p
            bucket[2] += label
    if not stats:
        raise ValueError("No verified history rows found for the evaluation period.")
    report = {}
    for key, item in stats.items():
        n = item["count"]
        report[key] = {"count": n, "turnout_rate": item["voted"] / n,
                       "mean_probability": item["sum_probability"] / n,
                       "brier_score": item["brier_sum"] / n,
                       "baseline_probability": artifact["baseline_rate"],
                       "baseline_brier_score": item["baseline_brier_sum"] / n,
                       "log_loss": item["log_loss_sum"] / n,
                       "calibration": [
                           {"bin": k, "count": b[0], "mean_probability": b[1] / b[0],
                            "turnout_rate": b[2] / b[0]}
                           for k, b in sorted(item["bins"].items())
                       ]}
    print(json.dumps(report, indent=2))


def read_candidates(path, election_id):
    with open(path, newline="", encoding="utf-8-sig") as file:
        reader = csv.DictReader(file)
        if reader.fieldnames != ["VoterKey"]:
            raise ValueError("Candidates CSV must have exactly one column named VoterKey.")
        seen = set()
        for row in reader:
            if None in row:
                raise ValueError("Each candidates CSV row must contain exactly one VoterKey.")
            try:
                voter = int(row["VoterKey"])
            except (TypeError, ValueError) as exc:
                raise ValueError("Each VoterKey must be a positive integer.") from exc
            if voter <= 0 or voter in seen:
                raise ValueError("VoterKey values must be positive and unique.")
            seen.add(voter)
            yield (voter, election_id)


def predict(connection, args):
    artifact = load_model(args.model)
    as_of = getattr(args, "as_of", None) or dt.date.today()
    if as_of > dt.date.today():
        raise ValueError("The as-of date cannot be in the future.")
    if as_of < dt.date.fromisoformat(artifact["train_end"]):
        raise ValueError("The as-of date must not precede the training end date.")
    validate_history(connection)
    cursor = connection.cursor()
    election = cursor.execute(
        "SELECT ElectionDate FROM dbo.Elections WHERE ElectionId = ? AND StateCode = 'OH'",
        args.election_id).fetchone()
    if not election:
        raise ValueError("Ohio election not found.")
    election_date = election[0]
    require_future(artifact, election_date)
    if as_of >= election_date:
        raise ValueError("The as-of date must be before the election.")
    cursor.execute("CREATE TABLE #Candidates (VoterKey bigint NOT NULL PRIMARY KEY, ElectionId bigint NOT NULL)")
    count = 0
    chunk = []
    for candidate in read_candidates(args.candidates, args.election_id):
        chunk.append(candidate)
        if len(chunk) == BATCH_SIZE:
            cursor.executemany("INSERT INTO #Candidates VALUES (?, ?)", chunk)
            count += len(chunk)
            chunk.clear()
    if chunk:
        cursor.executemany("INSERT INTO #Candidates VALUES (?, ?)", chunk)
        count += len(chunk)
    if not count:
        raise ValueError("Candidates CSV is empty.")
    invalid = cursor.execute("""
        SELECT TOP (1) c.VoterKey FROM #Candidates c
        LEFT JOIN dbo.Voter v ON v.VoterKey = c.VoterKey
        WHERE v.VoterKey IS NULL OR v.SourceState <> 'OH' OR v.SourceState IS NULL
           OR v.StateRegistrationDate IS NULL OR v.StateRegistrationDate > ?
           OR v.StateRegistrationDate >= ?
           OR v.StateRegistrationDate > ?
    """, election_date - dt.timedelta(days=artifact["days"]), election_date, as_of).fetchone()
    if invalid:
        raise ValueError(f"Candidate {invalid[0]} is missing or not registered by the as-of date and cutoff.")
    output = Path(args.output)
    if output.exists():
        raise ValueError("Output already exists; choose a new path.")
    summary = Path(args.summary) if getattr(args, "summary", None) else None
    if summary and (summary == output or summary.exists()):
        raise ValueError("Summary output must be a different, new path.")
    temporary = None
    summary_temporary = None
    published_output = False
    try:
        with tempfile.NamedTemporaryFile(mode="w", newline="", encoding="utf-8",
                                         dir=output.parent, delete=False) as file:
            temporary = Path(file.name)
            writer = csv.writer(file)
            writer.writerow(["VoterKey", "ElectionId", "Probability"])
            written = 0
            groups = defaultdict(lambda: [0, 0.0])
            for rows in batches(connection, PREDICTION_TARGETS, election_date, election_date,
                                artifact["days"], as_of):
                probabilities = artifact["model"].predict_proba(matrix(rows, artifact["days"]))[:, 1]
                writer.writerows((row[0], row[1], float(p)) for row, p in zip(rows, probabilities))
                if summary:
                    for row, p in zip(rows, probabilities):
                        group = groups[(row[10], row[11], row[9])]
                        group[0] += 1
                        group[1] += float(p)
                written += len(rows)
        if written != count:
            raise ValueError("Not all candidates were scored; check election and voter records.")
        if summary:
            with tempfile.NamedTemporaryFile(mode="w", newline="", encoding="utf-8",
                                             dir=summary.parent, delete=False) as file:
                summary_temporary = Path(file.name)
                writer = csv.writer(file)
                writer.writerow(["ElectionId", "ElectionDate", "AsOf", "ResidentialZip", "PrecinctKey",
                                 "PriorPartyAffiliation", "Candidates", "ExpectedVoters", "MeanProbability"])
                for (zipcode, precinct, party), (n, total) in groups.items():
                    writer.writerow([args.election_id, election_date.isoformat(), as_of.isoformat(), zipcode,
                                     precinct, party, n, total, total / n])
        os.link(temporary, output)
        published_output = True
        if summary:
            os.link(summary_temporary, summary)
    except (OSError, ValueError):
        if published_output:
            output.unlink()
        raise
    finally:
        if temporary and temporary.exists():
            temporary.unlink()
        if summary_temporary and summary_temporary.exists():
            summary_temporary.unlink()
    print(f"Scored {written} candidates; output saved to {output}.")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    training = commands.add_parser("train")
    training.add_argument("--start", type=parse_date, required=True)
    training.add_argument("--end", type=parse_date, default=dt.date(2024, 12, 31))
    training.add_argument("--days", type=int, default=30)
    training.add_argument("--model", required=True)
    evaluation = commands.add_parser("evaluate")
    evaluation.add_argument("--start", type=parse_date, required=True)
    evaluation.add_argument("--end", type=parse_date, required=True)
    evaluation.add_argument("--model", required=True)
    prediction = commands.add_parser("predict")
    prediction.add_argument("--model", required=True)
    prediction.add_argument("--election-id", type=int, required=True)
    prediction.add_argument("--candidates", required=True)
    prediction.add_argument("--output", required=True)
    prediction.add_argument("--summary", help="Write grouped ZIP, precinct, and prior party estimates to a new CSV.")
    prediction.add_argument("--as-of", type=parse_date, help="Latest history date to use (default: today).")
    args = parser.parse_args(argv)
    if hasattr(args, "start") and args.start > args.end:
        parser.error("--start must not be after --end")
    if args.command == "train" and args.days < 0:
        parser.error("--days must be nonnegative")
    try:
        with connect() as connection:
            {"train": train, "evaluate": evaluate, "predict": predict}[args.command](connection, args)
    except (ValueError, OSError, pyodbc.Error) as exc:
        print(f"Error: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
