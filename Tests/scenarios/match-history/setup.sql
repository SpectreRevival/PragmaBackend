-- matches are recorded by the game server, so there is no rpc to create one
INSERT INTO match_history (
    match_id, match_date, queue_name, queue_game_mode, queue_game_map, overtime_enabled, region, is_ranked,
    is_abandoned_match, abandoned_player_ids, surrendered_team
) VALUES (
    'a1a1a1a1-0000-4000-8000-000000000001', to_timestamp(1740507440.512), 'ranked', 'Standard', 'Skyway', TRUE, 'uscentral-1', TRUE,
    FALSE, ARRAY['$player1.id']::UUID [], -1
);

INSERT INTO match_history_team_data (
    match_id, team_number, rounds_played, rounds_won, xp_per_round, xp_per_round_won, team_id, current_rank_id,
    previous_rank_id, current_ranked_rating, previous_ranked_rating, ranked_rating_delta, match_placement_data,
    num_ranked_matches, fans_per_round, fans_per_round_won, used_team_rank, is_full_team_in_party
) VALUES
('a1a1a1a1-0000-4000-8000-000000000001', 0, 3, 4, 5, 6, '00000007-0000-0000-0000-000000000000', 8, 9, 10, 11, 12, ARRAY['matchPlacementData', 'matchPlacementData'], 14, 15, 16, TRUE, FALSE),
('a1a1a1a1-0000-4000-8000-000000000001', 1, 3, 4, 5, 6, '00000007-0000-0000-0000-000000000000', 8, 9, 10, 11, 12, ARRAY['matchPlacementData', 'matchPlacementData'], 14, 15, 16, TRUE, FALSE);

INSERT INTO match_history_player_data (
    match_id, team_number, player_id, native_platform_id, saved_player_name, selected_banner_catalog_id, saved_sponsor_name, sponsor_game_id, is_anonymous_player, has_crew_score_earned, teammate_index, num_kills, num_assists, num_deaths, total_damage, current_rank_id, previous_rank_id, current_ranked_rating, previous_ranked_rating, ranked_rating_delta, crew_score, crew_id, division_id, division_type, match_placement_data, num_ranked_matches
) VALUES
('a1a1a1a1-0000-4000-8000-000000000001', 0, '$player0.id', 'nativePlatformId', 'Player "Zero"', 'selectedBannerCatalogId', 'savedSponsorName', 'sponsorGameId', FALSE, TRUE, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, '00000016-0000-0000-0000-000000000000', '00000017-0000-0000-0000-000000000000', 'League3', ARRAY['matchPlacementData', 'matchPlacementData'], 26),
('a1a1a1a1-0000-4000-8000-000000000001', 1, '$player1.id', 'nativePlatformId', 'Player One', 'selectedBannerCatalogId', 'savedSponsorName', 'sponsorGameId', FALSE, TRUE, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, '00000016-0000-0000-0000-000000000000', '00000017-0000-0000-0000-000000000000', 'League3', ARRAY['matchPlacementData', 'matchPlacementData'], 26);
