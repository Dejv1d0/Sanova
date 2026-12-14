using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Sanova.Models
{
    internal class SongModel
    {
        public string Title { get; set; } = "Unknown";
        public string? Path { get; set; } // Tutaj sprawdzic czy nie jakis konkretny typ do ścieżek zamiast stringa
    }
}
