<?php

use Cube\Data\Database\Database;
use Cube\Data\Database\Migration\Migration;
use Cube\Data\Database\Migration\Plan;
use Cube\Data\Models\ModelField;

return new class extends Migration
{
    public function up(Plan $plan, Database $database)
    {
        // Patterns of the workspace events its configuration also receives, as a JSON list ; null keeps it closed
        $plan->addColumn('beacon', ModelField::string('receive_workspace', 2500));
        $plan->addColumn('beacon', ModelField::boolean('emit_to_workspace')->notNull()->default(false));
    }

    public function down(Plan $plan, Database $database)
    {
        $plan->dropColumn('beacon', 'emit_to_workspace');
        $plan->dropColumn('beacon', 'receive_workspace');
    }
};
