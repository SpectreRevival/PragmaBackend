-- No RPC creates a crew, a division or a league. A test is retried with new players, so what it made before is removed.
-- Player 0 is in the first crew. Player 1 is in no crew and has played enough matches to join one.
DELETE FROM crew_players WHERE crew_id = 'c0000000-0000-4000-8000-000000000001';

INSERT INTO leagues (league_id, league_name_idx, status)
VALUES ('c0000000-0000-4000-8000-0000000000aa', 3, 'Active')
ON CONFLICT DO NOTHING;

INSERT INTO divisions (division_id, division_name, division_type, rules)
VALUES ('c0000000-0000-4000-8000-0000000000dd', 'LEAGUE3 Division', 'League3', ROW(80, 7, 180)::crewdivisionrules)
ON CONFLICT DO NOTHING;

INSERT INTO crews (
    crew_id, crew_name, status, star_players, crew_total_score, home_turf, spotlight_start_hour,
    spotlight_duration_time_minutes, created_date, promotions_count, relegations_count, competition_count, record_score,
    first_place_count, last_place_count, league_champion_count, eligibility_key, wildcard_points_score, lifetime_score,
    league_id, division_id, crew_locked
) VALUES
('c0000000-0000-4000-8000-000000000001', 'Seeded Crew', 'Open', hstore('MVP', '$player0.id'), 1551, 'Metro_P', 2,
 60, '2024-08-14T02:19:23Z', 1, 0, 1, 2467, 0, 0, 0, ROW('CrossPlayPlatformPc')::creweligibilitykey, 184, 3139,
 'c0000000-0000-4000-8000-0000000000aa', 'c0000000-0000-4000-8000-0000000000dd', FALSE),
('c0000000-0000-4000-8000-000000000002', 'Leading Crew', 'Filled', ''::hstore, 3232, 'Commons_P', 8,
 60, '2024-08-01T10:00:00Z', 0, 0, 1, 3000, 0, 0, 0, NULL, 300, 3000,
 'c0000000-0000-4000-8000-0000000000aa', 'c0000000-0000-4000-8000-0000000000dd', FALSE)
ON CONFLICT DO NOTHING;

INSERT INTO crew_players (player_id, crew_id, weekly_points, lifetime_points, last_joined_crew_date)
VALUES ('$player0.id', 'c0000000-0000-4000-8000-000000000001', 81, 248, NULL);

-- last week, which started on the Tuesday at 09:00 UTC before the current one
INSERT INTO past_crews (
    crew_id, week_start, division_id, player_points_score, wildcard_points_score, lifetime_score, roster_count,
    filled_point_slots_count, matches_played_count
)
SELECT crew_id::uuid, week_start, 'c0000000-0000-4000-8000-0000000000dd', player_points, wildcard_points, lifetime, roster, slots, matches
FROM (
    SELECT (date_trunc('week', (now() AT TIME ZONE 'utc') - interval '33 hours') + interval '33 hours' - interval '7 days') AT TIME ZONE 'utc' AS week_start
) AS week, (VALUES
    ('c0000000-0000-4000-8000-000000000001', 2467, 672, 3139, 54, 215, 371),
    ('c0000000-0000-4000-8000-000000000002', 2000, 500, 2500, 50, 200, 300)
) AS past (crew_id, player_points, wildcard_points, lifetime, roster, slots, matches)
ON CONFLICT DO NOTHING;

UPDATE profile_data SET games_remaining_until_crew_join = 0 WHERE player_id = '$player1.id';
