CREATE TABLE fleet_runs (
    id uuid PRIMARY KEY,
    request_id uuid NOT NULL UNIQUE,
    scenario_id text NOT NULL,
    scenario_version integer NOT NULL,
    replay_version integer NOT NULL,
    simulation_build text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    result jsonb NOT NULL,
    replay jsonb NOT NULL
);
