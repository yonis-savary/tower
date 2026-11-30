<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;
use Cube\Data\Models\ModelField;

return new class extends Migration
{
    public function up(Plan $plan, Database $database)
    {
        $plan->addColumn('history', ModelField::integer('parent')->nullable()->references('history', 'id'));

        $plan->create('beacon', [
            ModelField::id(),
            ModelField::integer('workspace')->notNull()->references('workspace', 'id'),
            ModelField::string('name', 100)->notNull(),
            // No foreign key : the history purge and the beacon purge run in no given order
            ModelField::integer('history')->notNull(),
            ModelField::integer('created_by')->notNull()->references('user', 'id'),
            ModelField::datetime('expires_at')->notNull(),
            ModelField::datetime('expired_at'),
            ModelField::datetime('created_at')->notNull(),
        ]);

        $plan->addColumn('webhook', ModelField::integer('beacon')->nullable()->references('beacon', 'id'));
        $plan->addColumn('access_key', ModelField::integer('beacon')->nullable()->references('beacon', 'id'));
    }

    public function down(Plan $plan, Database $database)
    {
        $plan->dropColumn('access_key', 'beacon');
        $plan->dropColumn('webhook', 'beacon');
        $plan->dropTable('beacon');
        $plan->dropColumn('history', 'parent');
    }
};
