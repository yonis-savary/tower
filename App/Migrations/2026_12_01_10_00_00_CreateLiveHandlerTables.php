<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;
use Cube\Data\Models\ModelField;

return new class extends Migration
{
    public function up(Plan $plan, Database $database)
    {
        $plan->create('live_handler', [
            ModelField::id(),
            ModelField::integer('workspace')->notNull()->references('workspace', 'id'),
            ModelField::integer('user')->notNull()->references('user', 'id'),
            ModelField::string('name', 100)->notNull(),
            ModelField::integer('position')->notNull(),
            ModelField::string('language', 10)->notNull(),
            ModelField::string('source')->notNull(),
            ModelField::string('config')->notNull(),
            ModelField::string('listen', 2500)->notNull(),
            ModelField::boolean('enabled')->notNull(),
            ModelField::integer('version')->notNull(),
            ModelField::datetime('created_at')->notNull(),
            ModelField::datetime('updated_at')->notNull(),
        ]);

        $plan->create('live_handler_version', [
            ModelField::id(),
            ModelField::integer('live_handler')->notNull()->references('live_handler', 'id'),
            ModelField::integer('version')->notNull(),
            ModelField::string('name', 100)->notNull(),
            ModelField::string('language', 10)->notNull(),
            ModelField::string('source')->notNull(),
            ModelField::string('config')->notNull(),
            ModelField::string('listen', 2500)->notNull(),
            ModelField::integer('user')->notNull()->references('user', 'id'),
            ModelField::string('origin', 20)->notNull(),
            ModelField::datetime('created_at')->notNull(),
        ]);

        $plan->create('live_handler_run', [
            ModelField::id(),
            ModelField::integer('live_handler')->notNull()->references('live_handler', 'id'),
            ModelField::integer('version')->notNull(),
            // No foreign key : the history purge and the run purge run in no given order
            ModelField::integer('history'),
            ModelField::string('event', 100)->notNull(),
            ModelField::boolean('manual')->notNull(),
            ModelField::string('status', 20)->notNull(),
            ModelField::integer('exit_code'),
            ModelField::string('output'),
            ModelField::string('errors'),
            ModelField::string('next'),
            ModelField::integer('duration_ms'),
            ModelField::datetime('created_at')->notNull(),
        ]);

        $plan->addColumn('api_token', ModelField::integer('live_handler')->nullable()->references('live_handler', 'id'));
    }

    public function down(Plan $plan, Database $database)
    {
        $plan->dropColumn('api_token', 'live_handler');
        $plan->dropTable('live_handler_run');
        $plan->dropTable('live_handler_version');
        $plan->dropTable('live_handler');
    }
};
