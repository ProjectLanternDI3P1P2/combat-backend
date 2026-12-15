# Communication patterns for the game platform

The platform uses Traefik as its only public entry point, SignalR/WebSocket for gameplay, HTTPS/REST for non-gameplay frontend operations, gRPC with Protocol Buffers for immediate service-to-service calls, and RabbitMQ with versioned Protocol Buffers contracts for idempotent asynchronous business events.

Dungeon, Player, and Combat use a shared, authenticated Redis backplane in production. Each service uses its own Redis channel prefix to distribute SignalR messages and group notifications across its replicas. Redis Pub/Sub messages are transient. Gameplay state stays in the owning service's database.

Traefik keeps HTTP requests for a negotiated SignalR connection on the same pod. A single-instance local or test API can run without Redis.
