CREATE TABLE fleet_campaigns (
    id uuid PRIMARY KEY,
    revision integer NOT NULL CHECK (revision >= 0),
    state jsonb NOT NULL
);

CREATE TABLE fleet_campaign_orders (
    campaign_id uuid NOT NULL REFERENCES fleet_campaigns(id) ON DELETE CASCADE,
    request_id uuid NOT NULL,
    revision integer NOT NULL CHECK (revision > 0),
    intent jsonb NOT NULL,
    result jsonb NOT NULL,
    PRIMARY KEY (campaign_id, request_id),
    UNIQUE (campaign_id, revision)
);
