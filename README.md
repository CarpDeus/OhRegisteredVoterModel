# OhRegisteredVoterModel
All of the bits and bobs used to generate a ML Model for Ohio Registered Voters.

## Download the data from the Ohio Secretary of State Website
The first thing to do is to download the files from [Statewide Voter Files Download Page](https://www6.ohiosos.gov/ords/f?p=VOTERFTP:STWD:::#stwdVtrFiles) There are other options that have the same data diced differently but I want the whole state
so, download all of the files on that page, currently 4 files. Once you have the files, since they are gz files, you will need to extract them to a folder so you have the text files to process.

Once the files are extracted, use the executable created from the [PreProcessing solution](https://github.com/CarpDeus/OhRegisteredVoterModel/tree/main/Data/PreprocessingData) to parse them and then load the generated files separately:
```
.\PreprocessingData.exe parse -i F:\VoterData\Input\Ohio -o F:\VoterData\Output\Ohio\PreprocessedData
.\PreprocessingData.exe load -i F:\VoterData\Output\Ohio\PreprocessedData -c "<connection-string>"
```
See the [preprocessing README](Data/PreprocessingData/README.md) for staging requirements and the optional `--clear-existing` flag.

For the SQL Server-backed turnout model baseline, see the [turnout model guide](TurnoutModel/README.md).
