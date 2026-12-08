import datetime as dt
import csv
import io
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import MagicMock, patch

import numpy as np

import turnout


class TurnoutTests(unittest.TestCase):
    def test_feature_dict_uses_age_at_cutoff_and_previous_party(self):
        row = (1, 2, dt.date(2024, 11, 5), 1, 2, dt.date(2000, 10, 10), 1, 3, 2, 7)
        features = turnout.feature_dict(row, 30)
        self.assertEqual((features["age"], features["party=7"], features["prior_rate"]),
                         (0.23, 1.0, 2 / 3))

    def test_feature_dict_rejects_future_birth_and_handles_missing(self):
        row = (1, 2, dt.date(2024, 11, 5), 1, 2, None, 0, 0, 0, None)
        self.assertEqual(turnout.feature_dict(row, 30)["age_missing"], 1.0)
        with self.assertRaises(ValueError):
            turnout.feature_dict(row[:5] + (dt.date(2025, 1, 1),) + row[6:], 30)

    def test_feature_dict_distinguishes_election_cycles_and_type(self):
        row = (1, 2, dt.date(2024, 11, 5), 1, 2, None, 0, 0, 0, None)
        for year, cycle in [(2016, "presidential"), (2020, "presidential"),
                            (2024, "presidential"), (2018, "national"),
                            (2022, "national"), (2027, "off")]:
            features = turnout.feature_dict(row[:2] + (dt.date(year, 11, 5),) + row[3:], 30)
            self.assertEqual(features["cycle=" + cycle], 1.0)
            self.assertEqual(features["type_cycle=1:" + cycle], 1.0)

    def test_cutoff_must_be_after_training(self):
        artifact = {"train_end": "2024-12-31", "days": 30}
        with self.assertRaises(ValueError):
            turnout.require_future(artifact, dt.date(2025, 1, 15))
        turnout.require_future(artifact, dt.date(2025, 2, 1))

    def test_candidates_require_unique_positive_keys(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "voters.csv"
            path.write_text("VoterKey\n12\n12\n", encoding="utf-8")
            with self.assertRaises(ValueError):
                list(turnout.read_candidates(path, 3))

    def test_train_and_evaluate_with_chronological_batches(self):
        rows = [
            (1, 1, dt.date(2024, 11, 5), 1, 1, dt.date(1980, 1, 1), 0, 1, 0, None),
            (2, 1, dt.date(2024, 11, 5), 1, 1, dt.date(1970, 1, 1), 1, 2, 2, 2),
        ]
        with tempfile.TemporaryDirectory() as directory:
            model_path = str(Path(directory) / "model.joblib")
            train_args = SimpleNamespace(start=dt.date(2024, 1, 1), end=dt.date(2024, 12, 31),
                                         days=30, model=model_path)
            eval_args = SimpleNamespace(start=dt.date(2025, 5, 1), end=dt.date(2025, 5, 1),
                                        model=model_path)
            later = [r[:1] + (3, dt.date(2025, 5, 1)) + r[3:] for r in rows]
            with patch.object(turnout, "validate_history"), patch.object(
                turnout, "batches", side_effect=[[rows], [later]]
            ), patch("sys.stdout", new_callable=io.StringIO) as stdout:
                turnout.train(None, train_args)
                turnout.evaluate(None, eval_args)
            self.assertIn('"brier_score"', stdout.getvalue())
            artifact = turnout.load_model(model_path)
            probabilities = artifact["model"].predict_proba(turnout.matrix(later, 30))
            self.assertTrue(np.allclose(probabilities.sum(axis=1), 1))

    def test_predict_writes_only_requested_candidate_probabilities(self):
        row = (1, 3, dt.date(2025, 5, 1), 1, 1, dt.date(1980, 1, 1), None, 1, 1, 2, "01234", 7)
        row2 = (2, 3, dt.date(2025, 5, 1), 1, 1, dt.date(1980, 1, 1), None, 0, 0, None, "01234", 7)
        row3 = (3, 3, dt.date(2025, 5, 1), 1, 1, dt.date(1980, 1, 1), None, 2, 1, 2, "01234", 7)
        cursor = MagicMock()
        cursor.execute.return_value = cursor
        cursor.fetchone.side_effect = [(dt.date(2025, 5, 1),), None]
        connection = MagicMock()
        connection.cursor.return_value = cursor
        model = MagicMock()
        model.predict_proba.return_value = np.array([[0.3, 0.7], [0.8, 0.2], [0.6, 0.4]])
        artifact = {"train_end": "2024-12-31", "days": 30, "model": model}
        with tempfile.TemporaryDirectory() as directory:
            candidates = Path(directory) / "voters.csv"
            candidates.write_text("VoterKey\n1\n2\n3\n", encoding="utf-8")
            output = Path(directory) / "output.csv"
            summary = Path(directory) / "summary.csv"
            args = SimpleNamespace(model="unused", election_id=3, candidates=candidates, output=output,
                                   summary=summary, as_of=dt.date(2025, 1, 1))
            with patch.object(turnout, "load_model", return_value=artifact), patch.object(
                turnout, "validate_history"
            ), patch.object(turnout, "batches", return_value=[[row, row2, row3]]) as batches, patch(
                "sys.stdout", new_callable=io.StringIO
            ):
                turnout.predict(connection, args)
            self.assertEqual(batches.call_args.args[-1], args.as_of)
            self.assertEqual(output.read_text().splitlines(), [
                "VoterKey,ElectionId,Probability", "1,3,0.7", "2,3,0.2", "3,3,0.4"
            ])
            with summary.open(newline="") as file:
                groups = list(csv.DictReader(file))
            self.assertEqual([(g["ResidentialZip"], g["PrecinctKey"], g["PriorPartyAffiliation"],
                               g["Candidates"], float(g["ExpectedVoters"]), float(g["MeanProbability"]))
                              for g in groups],
                             [("01234", "7", "2", "2", 1.1, 0.55), ("01234", "7", "", "1", 0.2, 0.2)])

    def test_predict_rejects_as_of_before_training(self):
        artifact = {"train_end": "2024-12-31", "days": 30}
        args = SimpleNamespace(model="unused", as_of=dt.date(2024, 12, 30))
        with patch.object(turnout, "load_model", return_value=artifact):
            with self.assertRaisesRegex(ValueError, "must not precede"):
                turnout.predict(None, args)


if __name__ == "__main__":
    unittest.main()
