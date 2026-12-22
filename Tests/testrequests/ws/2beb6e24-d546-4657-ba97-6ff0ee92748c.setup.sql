-- The crew that GetCrewLegacyDataV1Request asks for, and its league. A test is retried, so the rows may exist already.
INSERT INTO leagues (league_id, league_name_idx, status)
VALUES ('45f1d175-5c16-4619-b1e9-f942b6dff6b0', 19, 'Active')
ON CONFLICT DO NOTHING;

INSERT INTO crews (
    crew_id, crew_name, status, star_players, crew_total_score, home_turf, spotlight_start_hour,
    spotlight_duration_time_minutes, created_date, promotions_count, relegations_count, competition_count, record_score,
    first_place_count, last_place_count, league_champion_count, wildcard_points_score, lifetime_score, league_id, crew_locked
) VALUES (
    'ebc4c447-00b0-4ca0-995b-915b4ab8a8fc', 'New Crew', 'Open', ''::hstore, 0, 'Commons_P', 2,
    60, '2024-09-20T02:20:43Z', 0, 0, 0, 0,
    0, 0, 0, 0, 0, '45f1d175-5c16-4619-b1e9-f942b6dff6b0', FALSE
)
ON CONFLICT DO NOTHING;
