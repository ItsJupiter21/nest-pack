//! Native runner for the bench: `nest-sparrow <request.json>` (or the request on stdin) prints the answer as JSON.
use std::io::Read;

fn main() -> anyhow::Result<()> {
    // `nest-sparrow --fill <request.json>`: a FillRequest instead (parts in holes)
    let fill = std::env::args().nth(1).as_deref() == Some("--fill");
    let text = match std::env::args().nth(if fill { 2 } else { 1 }) {
        Some(path) => std::fs::read_to_string(path)?,
        None => {
            let mut s = String::new();
            std::io::stdin().read_to_string(&mut s)?;
            s
        }
    };
    if fill {
        let request: nest_pack_sparrow::FillRequest = serde_json::from_str(&text)?;
        println!("{}", serde_json::to_string(&nest_pack_sparrow::fill(&request)?)?);
        return Ok(());
    }
    let request: nest_pack_sparrow::Request = serde_json::from_str(&text)?;
    let answer = nest_pack_sparrow::solve(&request)?;
    println!("{}", serde_json::to_string(&answer)?);
    Ok(())
}
