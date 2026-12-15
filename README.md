# Bolton Cup

## Overview

This is the repository for the software tools developed for the Bolton Cup hockey tournament. It is a full-stack web platform for managing tournament registration, team and player data, game scheduling, scoring, and statistics.

**Website:** [https://boltoncup.ca](https://boltoncup.ca)

## Development

Run the dev stack for convenience (API + Auth Web UI)

```shell
docker-compose -f docker/webapi.yml -f docker/dev-stack.yml --env-file .env up -d --build
```
