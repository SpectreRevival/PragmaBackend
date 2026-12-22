-- The crew that GetCrewLegacyDataV1Request asks for. A test is retried, so the row may exist already.
INSERT INTO crew_legacy_data (
    crew_id, competition_count, record_score, league_champion_count, first_place_count, last_place_count,
    lifetime_score, promotion_count, relegation_count, crew_info, league_info
) VALUES (
    'ebc4c447-00b0-4ca0-995b-915b4ab8a8fc', 0, 0, 0, 0, 0,
    0, 0, 0,
    ROW('ebc4c447-00b0-4ca0-995b-915b4ab8a8fc', 'Open', 'Commons_P', 2, 60, '2024-09-20T02:20:43Z', NULL, 0)::crewinfoentry,
    ROW('45f1d175-5c16-4619-b1e9-f942b6dff6b0', 19, 'Active')::crewleagueentry
)
ON CONFLICT DO NOTHING;
