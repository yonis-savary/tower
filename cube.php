<?php

use App\Domain\AccessKey\Connector\ConnectorConfiguration;
use App\Models\User;
use App\Push\PushConfiguration;
use App\Sandbox\SandboxConfiguration;
use App\Security\ActiveUserAuthentication;
use App\Security\RegistrationConfiguration;
use Cube\Core\Autoloader\Applications;
use Cube\Core\Autoloader\AutoloaderConfiguration;
use Cube\Data\Database\DatabaseConfiguration;
use Cube\Data\DateTimeConfiguration;
use Cube\Data\OpenAPI\OpenAPIConfiguration;
use Cube\Env\Session\Drivers\DatabaseSession;
use Cube\Env\Session\SessionConfiguration;
use Cube\Security\Authentication\AuthenticationConfiguration;
use Cube\Web\Router\RouterConfiguration;
use Cube\Web\Websocket\Broadcast\BroadcastConfiguration;
use Cube\Web\Websocket\Servers\WebsocketConfiguration;

use function Cube\env;

// The address devices and browsers open the websocket on : the public one behind a reverse proxy,
// the published port of the websocket container otherwise
$websocketUrl = parse_url(env('TOWER_WEBSOCKET_URL') ?: 'ws://localhost:' . env('TOWER_WEBSOCKET_PORT', '8088'));
if (!in_array($websocketUrl['scheme'] ?? null, ['ws', 'wss'], true) || !isset($websocketUrl['host']) || isset($websocketUrl['path']) && '/' !== $websocketUrl['path'])
    throw new InvalidArgumentException('TOWER_WEBSOCKET_URL must look like wss://tower.example.com, without a path');

return [
    // The list of your applications to load
    new Applications('App'),

    // The timezone crons, the agenda and the days of the history are read in ; dates are stored in UTC
    new DateTimeConfiguration(timezone: env('APP_TIMEZONE') ?: 'Europe/Paris'),

    new DatabaseConfiguration(
        driver: 'mysql',
        database: env('DB_NAME'),
        host: env('DB_HOST'),
        port: (int) env('DB_PORT', 3306),
        user: env('DB_USER'),
        password: env('DB_PASSWORD'),
    ),

    new WebsocketConfiguration(
        httpHost: '0.0.0.0',
        broadcastSecret: env('WEBSOCKET_SECRET') ?: null, // Empty, every broadcast would match it : null makes the server refuse to start
        allowedOrigins: explode(',', env('WEBSOCKET_ALLOWED_ORIGINS', 'http://localhost:' . env('TOWER_VITE_DEV_PORT', '5173') . ',http://localhost:' . env('TOWER_HTTP_PORT', '8081'))),
    ),

    new BroadcastConfiguration(
        socketHost: $websocketUrl['scheme'] . '://' . $websocketUrl['host'],
        socketPort: $websocketUrl['port'] ?? ('wss' === $websocketUrl['scheme'] ? 443 : 80),
        httpHost: 'websocket',
    ),

    // Class discovery is cached in production only : force it on or off here
    // new AutoloaderConfiguration(cached: true),

    new RouterConfiguration(securityHeaders: [
        'X-Frame-Options' => 'DENY',
        // The build loads no inline script : an injected one would not run
        'Content-Security-Policy' => "script-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
        // Images of the documentation may come from other sites : they do not learn the page that shows them
        'Referrer-Policy' => 'same-origin',
    ]),

    new SessionConfiguration(driver: new DatabaseSession()),

    new AuthenticationConfiguration(
        new ActiveUserAuthentication(
            model: User::class,
            loginFields: 'email',
            passwordField: 'password_hash',
        )
    ),

    // Close public registration here
    // Closed : accounts are created with `php do app:create-user <email>`
    new RegistrationConfiguration(open: (bool) env('REGISTRATION_OPEN')),

    // Push notifications : hidden in the front while a key is missing, see `php do app:push-keys`
    new PushConfiguration(
        publicKey: env('VAPID_PUBLIC_KEY'),
        privateKey: env('VAPID_PRIVATE_KEY'),
        subject: env('VAPID_SUBJECT'),
    ),

    // Live handlers run in the sandbox service, reached through the socket of a shared volume
    new SandboxConfiguration(token: env('SANDBOX_TOKEN') ?: null),

    // A connector answering an event may describe the `next` events to trigger : false ignores them
    new ConnectorConfiguration(allowNextEvents: true),

    new OpenAPIConfiguration(
        outputFile: 'Frontend/openapi.json',
        title: 'Tower',
    ),
];
