namespace DevServer.EndToEnd;

/// <summary>The PHP pages a run publishes. Both answer in JSON.</summary>
internal static class Site
{
    /// <summary>Adds a database row and says who PHP runs as. The user is a SID, which no language or PATH changes.</summary>
    private const string Index =
        """
        <?php
        $db = new PDO('mysql:host=127.0.0.1;port={DATABASE_PORT}', 'root', '');
        $db->exec('CREATE DATABASE IF NOT EXISTS proof');
        $db->exec('CREATE TABLE IF NOT EXISTS proof.visit (id INT AUTO_INCREMENT PRIMARY KEY)');
        $db->exec('INSERT INTO proof.visit () VALUES ()');
        $user = (string) shell_exec(getenv('SystemRoot') . '\\System32\\whoami.exe /user /fo csv /nh');
        echo json_encode([
            'php' => PHP_VERSION,
            'database' => $db->query('SELECT VERSION()')->fetchColumn(),
            'rows' => (int) $db->query('SELECT COUNT(*) FROM proof.visit')->fetchColumn(),
            'user' => preg_match('/S-1-[0-9-]+/', $user, $match) ? $match[0] : '',
        ]);
        """;

    /// <summary>Opens one address both ways PHP can. curl and the stream functions read separate settings.</summary>
    private const string Https =
        """
        <?php
        $url = $_GET['url'];
        $curl = curl_init($url);
        curl_setopt_array($curl, [CURLOPT_NOBODY => true, CURLOPT_RETURNTRANSFER => true, CURLOPT_TIMEOUT => 20]);
        curl_exec($curl);
        $warnings = [];
        set_error_handler(function ($level, $text) use (&$warnings) { $warnings[] = $text; return true; });
        $options = ['http' => ['method' => 'HEAD', 'timeout' => 20, 'ignore_errors' => true]];
        $opened = file_get_contents($url, false, stream_context_create($options)) !== false;
        echo json_encode([
            'curl' => curl_errno($curl),
            'curlText' => curl_error($curl),
            'stream' => $opened,
            'streamText' => implode(' | ', $warnings),
        ], JSON_INVALID_UTF8_SUBSTITUTE);
        """;

    public static void Write(string directory, int databasePort)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "index.php"), Index.Replace("{DATABASE_PORT}", databasePort.ToString()));
        File.WriteAllText(Path.Combine(directory, "https.php"), Https);
    }
}
