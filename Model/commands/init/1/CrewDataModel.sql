-- The crew of a player is in crew_players, the points in crew_players and the division in crews. The generator only
-- creates missing tables, and these columns are NOT NULL, so a new profile cannot be inserted while they are there.
ALTER TABLE profile_data
	DROP COLUMN IF EXISTS crew_id,
	DROP COLUMN IF EXISTS crew_score,
	DROP COLUMN IF EXISTS division_type;

-- A profile used to start with 10 matches remaining before joining a crew. It takes 3.
UPDATE profile_data SET games_remaining_until_crew_join = 3 WHERE games_remaining_until_crew_join > 3;

-- The legacy data of a crew is made from crews and leagues.
DROP TABLE IF EXISTS crew_legacy_data;
