<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;
use Cube\Data\Models\ModelField;

return new class extends Migration
{
    public function up(Plan $plan, Database $database)
    {
        $plan->create('sprint_doc_page', [
            ModelField::id(),
            ModelField::integer('sprint')->notNull()->references('sprint', 'id'),
            ModelField::integer('page')->notNull()->references('doc_page', 'id'),
            ModelField::datetime('created_at')->notNull(),
        ]);
        $plan->addUniqueIndex('sprint_doc_page', ['sprint', 'page']);
    }

    public function down(Plan $plan, Database $database)
    {
        $plan->dropTable('sprint_doc_page');
    }
};
